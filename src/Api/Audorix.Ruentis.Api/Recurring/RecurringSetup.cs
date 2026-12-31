using System.Globalization;
using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Planning;
using Audorix.Ruentis.Application.Recurring;
using Audorix.Ruentis.Contracts.V1.Recurring;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Recurring;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Recurring;

/// <summary>Recurring messages and the dispatcher for all recurring tasks (Phase 174).</summary>
internal static class RecurringSetup
{
    public static RouteGroupBuilder MapRecurringEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapPost("/conversations/{conversationId:guid}/recurring", async (Guid conversationId, CreateRecurringMessageRequest request, HttpContext http, RecurringMessageService recurring, CancellationToken ct) =>
        {
            var view = await recurring.CreateAsync(http.User.RequireUserId(), conversationId, request.Body, request.MentionUserIds, ToRule(request.Schedule), ct);
            return TypedResults.Created($"/api/v1/recurring/{view.Task.Id}", ToResponse(view));
        }).RequireAuthorization().WithTags("Recurring messages")
            .WithSummary("A message that is sent again and again (20 per person), each time with the normal rules. Not for guests or website chats.");

        var group = v1.MapGroup("/recurring").RequireAuthorization().WithTags("Recurring messages");
        group.MapGet(string.Empty, async (HttpContext http, RecurringMessageService recurring, CancellationToken ct) =>
            TypedResults.Ok((await recurring.ListAsync(http.User.RequireUserId(), ct)).Select(ToResponse).ToList()))
            .WithSummary("Your recurring messages: the next to be sent first, paused ones last.");
        group.MapPut("/{id:guid}", async (Guid id, UpdateRecurringMessageRequest request, HttpContext http, RecurringMessageService recurring, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await recurring.UpdateAsync(http.User.RequireUserId(), id, request.Body, ToRule(request.Schedule), ct))))
            .WithSummary("Changes the text and when it repeats.");
        group.MapPost("/{id:guid}/pause", async (Guid id, HttpContext http, RecurringMessageService recurring, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await recurring.SetPausedAsync(http.User.RequireUserId(), id, paused: true, ct))))
            .WithSummary("Pauses it.");
        group.MapPost("/{id:guid}/resume", async (Guid id, HttpContext http, RecurringMessageService recurring, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await recurring.SetPausedAsync(http.User.RequireUserId(), id, paused: false, ct))))
            .WithSummary("Goes on with the next time from now.");
        group.MapDelete("/{id:guid}", async (Guid id, HttpContext http, RecurringMessageService recurring, CancellationToken ct) =>
        {
            await recurring.DeleteAsync(http.User.RequireUserId(), id, ct);
            return TypedResults.NoContent();
        }).WithSummary("Deletes it with its history. Messages already sent stay.");
        group.MapGet("/{id:guid}/runs", async (Guid id, HttpContext http, RecurringMessageService recurring, CancellationToken ct) =>
            TypedResults.Ok((await recurring.ListRunsAsync(http.User.RequireUserId(), id, ct)).Select(ToRun).ToList()))
            .WithSummary("The last 20 times it was due, newest first.");
        return v1;
    }

    private static RecurrenceRule ToRule(RecurrenceSchedule? schedule)
    {
        if (schedule is null || !Enum.TryParse<RecurrenceFrequency>(schedule.Frequency, ignoreCase: true, out var frequency)
            || !TimeOnly.TryParseExact(schedule.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            throw new DomainRuleException("recurrence_invalid", "Choose the days and the time.");
        }

        var days = new List<DayOfWeek>();
        foreach (var name in schedule.Weekdays ?? [])
        {
            days.Add(Enum.GetValues<DayOfWeek>().Where(d => string.Equals(d.ToString(), name, StringComparison.OrdinalIgnoreCase)).Cast<DayOfWeek?>().FirstOrDefault()
                ?? throw new DomainRuleException("recurrence_invalid", "Choose the days and the time."));
        }

        return RecurrenceRule.Create(frequency, days, schedule.DayOfMonth, time, schedule.TimeZone);
    }

    private static RecurringMessageResponse ToResponse(RecurringMessageView view)
    {
        var (task, conversation, lastRun) = view;
        var rule = task.Rule;
        return new RecurringMessageResponse(
            task.Id, task.ConversationId!.Value, conversation is null ? null : ConversationEndpoints.TypeName(conversation.Type), conversation?.Title, task.Data,
            new RecurrenceSchedule(Name(rule.Frequency), rule.Frequency == RecurrenceFrequency.Weekly ? rule.Days.Select(Name).ToList() : null,
                rule.Frequency == RecurrenceFrequency.Monthly ? rule.DayOfMonth : null, rule.Time.ToString("HH:mm", CultureInfo.InvariantCulture), rule.TimeZone),
            task.IsPaused ? "paused" : "active", task.PauseCode, task.IsPaused ? null : task.NextRunAtUtc, lastRun is null ? null : ToRun(lastRun));
    }

    private static RecurringRunResponse ToRun(RecurringRun run) =>
        new(new DateTimeOffset(run.DueTicks, TimeSpan.Zero), new DateTimeOffset(run.FinishedTicks, TimeSpan.Zero), Name(run.Outcome), run.Code);

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
}

/// <summary>
/// Looks for due tasks every <c>Planning:DispatchInterval</c> and runs up to four at a time. A task that takes long or fails
/// does not hold up the others.
/// </summary>
internal sealed class RecurringDispatchService(
    IServiceScopeFactory scopes, IOptions<PlanningSettings> settings, TimeProvider time, ILogger<RecurringDispatchService> logger) : Hosting.QuietBackgroundService
{
    private const int AtOnce = 4;

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var running = new List<Task>();
        using var timer = new PeriodicTimer(settings.Value.DispatchInterval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                running.RemoveAll(t => t.IsCompleted);
                try
                {
                    while (running.Count < AtOnce)
                    {
                        var token = Guid.NewGuid();
                        RecurringTask? task;
                        await using (var scope = scopes.CreateAsyncScope())
                        {
                            task = await scope.ServiceProvider.GetRequiredService<RecurringTaskRunService>().ClaimAsync(token, stoppingToken).ConfigureAwait(false);
                        }

                        if (task is null)
                        {
                            break;
                        }

                        running.Add(Task.Run(() => RunOneAsync(task, token, stoppingToken), CancellationToken.None));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Database unavailable or not migrated yet: try again on the next tick.
                    logger.LogDebug("Looking for recurring tasks failed ({ExceptionType}).", ex.GetType().Name);
                }
            }
        }
        finally
        {
            await Task.WhenAll(running).ConfigureAwait(false); // They stop with the same token.
        }
    }

    private async Task RunOneAsync(RecurringTask task, Guid token, CancellationToken stoppingToken)
    {
        try
        {
            var due = task.NextRunAtUtc;
            var outcome = RecurringOutcome.Failed;
            RecurringResult result;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            limit.CancelAfter(RecurringTaskRunService.TimeLimit);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                (due, outcome, result) = await scope.ServiceProvider.GetRequiredService<RecurringTaskRunService>().RunAsync(task, limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested && limit.IsCancellationRequested)
            {
                logger.LogWarning("The recurring task {TaskId} ({Kind}) took too long and was stopped.", task.Id, task.Kind);
                result = new RecurringResult("too_slow");
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                logger.LogError(ex, "The recurring task {TaskId} ({Kind}) failed.", task.Id, task.Kind);
                result = new RecurringResult("run_failed");
            }

            await using var finish = scopes.CreateAsyncScope();
            await finish.ServiceProvider.GetRequiredService<RecurringTaskRunService>().FinishAsync(task, token, due, outcome, result, stoppingToken).ConfigureAwait(false);
            if (task.UserId is { } userId)
            {
                await finish.ServiceProvider.GetRequiredService<RecurringMessageService>().ChangedAsync(userId, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await ReleaseAsync(task, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The result could not be saved. After the lease it is tried again, with the same due time.
            logger.LogError(ex, "The result of the recurring task {TaskId} could not be saved.", task.Id);
        }
    }

    /// <summary>The server stops: another one, or this one after its start, runs the task.</summary>
    private async Task ReleaseAsync(RecurringTask task, Guid token)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RecurringTaskRunService>().ReleaseAsync(task.Id, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogDebug("Giving back a recurring task failed ({ExceptionType}).", ex.GetType().Name);
        }
    }
}
