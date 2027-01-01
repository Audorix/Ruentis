using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Contracts.V1.Ai;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.Api.Ai;

/// <summary>Approved knowledge: its endpoints, and reading pages again (Phase 98, ADR-089).</summary>
internal static class KnowledgeSetup
{
    public static RouteGroupBuilder MapKnowledgeEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/organizations/{organizationId:guid}/knowledge").RequireAuthorization().WithTags("AI");
        group.MapGet("", async (Guid organizationId, HttpContext http, KnowledgeService service, IUserDirectory directory, CancellationToken ct) =>
            TypedResults.Ok(await ToResponsesAsync(await service.ListAsync(http.User.RequireUserId(), organizationId, ct), directory, ct)))
            .WithSummary("The questions, pages and documents AI answers may be based on, by title (owners and administrators).");
        group.MapGet("/{sourceId:guid}", async (Guid organizationId, Guid sourceId, HttpContext http, KnowledgeService service, CancellationToken ct) =>
        {
            var source = await service.GetAsync(http.User.RequireUserId(), organizationId, sourceId, ct);
            return TypedResults.Ok(new KnowledgeTextResponse(source.Id, source.Title, source.Text));
        }).WithSummary("The text of one, as answers see it.");
        group.MapPost("/questions", async (Guid organizationId, AddKnowledgeQuestionRequest request, HttpContext http, KnowledgeService service, IUserDirectory directory, CancellationToken ct) =>
            TypedResults.Ok(await FindAsync(http, service, directory, organizationId,
                (await service.AddQuestionAsync(http.User.RequireUserId(), organizationId, request.Question, request.Answer, ct)).Id, ct)))
            .WithSummary("Adds a question with its answer. An organization has at most 200 sources.");
        group.MapPost("/pages", async (Guid organizationId, AddKnowledgePageRequest request, HttpContext http, KnowledgeService service, IUserDirectory directory, CancellationToken ct) =>
            TypedResults.Ok(await FindAsync(http, service, directory, organizationId,
                (await service.AddPageAsync(http.User.RequireUserId(), organizationId, request.Address, request.Title, ct)).Id, ct)))
            .WithSummary("Adds a public web page and reads it. It is read again every day.");
        group.MapPost("/documents", async (Guid organizationId, HttpContext http, KnowledgeService service, IUserDirectory directory, CancellationToken ct) =>
            TypedResults.Ok(await FindAsync(http, service, directory, organizationId, (await MultipartUpload.ReadFileAsync(http, KnowledgeService.MaxFileBytes,
                (name, _, content) => service.AddDocumentAsync(http.User.RequireUserId(), organizationId, name, content, ct), ct, "knowledge_file_too_large")).Id, ct)))
            .WithSummary("Adds the text of a document. Field file: text, Markdown or Word (.docx), up to 5 MB. The file itself is not kept.");
        group.MapPut("/{sourceId:guid}", async (
            Guid organizationId, Guid sourceId, ChangeKnowledgeRequest request, HttpContext http, KnowledgeService service, IUserDirectory directory, CancellationToken ct) =>
        {
            await service.ChangeAsync(http.User.RequireUserId(), organizationId, sourceId, request.Title, request.Answer, ct);
            return TypedResults.Ok(await FindAsync(http, service, directory, organizationId, sourceId, ct));
        }).WithSummary("Changes the title, and the answer to a question.");
        group.MapPost("/{sourceId:guid}/file", async (Guid organizationId, Guid sourceId, HttpContext http, KnowledgeService service, IUserDirectory directory, CancellationToken ct) =>
        {
            await MultipartUpload.ReadFileAsync(http, KnowledgeService.MaxFileBytes,
                (name, _, content) => service.ReplaceDocumentAsync(http.User.RequireUserId(), organizationId, sourceId, name, content, ct), ct, "knowledge_file_too_large");
            return TypedResults.Ok(await FindAsync(http, service, directory, organizationId, sourceId, ct));
        }).WithSummary("Replaces a document with a newer file.");
        group.MapPost("/{sourceId:guid}/check", async (Guid organizationId, Guid sourceId, HttpContext http, KnowledgeService service, IUserDirectory directory, CancellationToken ct) =>
        {
            await service.CheckNowAsync(http.User.RequireUserId(), organizationId, sourceId, ct);
            return TypedResults.Ok(await FindAsync(http, service, directory, organizationId, sourceId, ct));
        }).WithSummary("Reads a page again now. When that fails, problem says why.");
        group.MapDelete("/{sourceId:guid}", async (Guid organizationId, Guid sourceId, HttpContext http, KnowledgeService service, CancellationToken ct) =>
        {
            await service.WithdrawAsync(http.User.RequireUserId(), organizationId, sourceId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Withdraws it: it is deleted with its text, and every later answer is made without it.");
        return v1;
    }

    internal static string Name(KnowledgeKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>As it is in the database now.</summary>
    private static async Task<KnowledgeSourceResponse> FindAsync(HttpContext http, KnowledgeService service, IUserDirectory directory, Guid organizationId, Guid id, CancellationToken ct)
    {
        var found = (await service.ListAsync(http.User.RequireUserId(), organizationId, ct)).Where(s => s.Id == id).ToList();
        return found.Count == 0 ? throw new ResourceNotFoundException("knowledge_not_found") : (await ToResponsesAsync(found, directory, ct))[0];
    }

    private static async Task<IReadOnlyList<KnowledgeSourceResponse>> ToResponsesAsync(IReadOnlyList<KnowledgeItem> items, IUserDirectory directory, CancellationToken ct)
    {
        var people = await directory.GetSummariesAsync(items.Select(i => i.ApprovedByUserId).Distinct().ToList(), ct);
        return items.Select(i => new KnowledgeSourceResponse(
            i.Id, Name(i.Kind), i.Title, i.Address, i.FileName, i.InUse, people.GetValueOrDefault(i.ApprovedByUserId)?.DisplayName,
            new DateTimeOffset(i.ApprovedAtTicks, TimeSpan.Zero), new DateTimeOffset(i.ChangedAtTicks, TimeSpan.Zero),
            i.CheckedAtTicks is { } read ? new DateTimeOffset(read, TimeSpan.Zero) : null, i.ErrorCode)).ToList();
    }
}

/// <summary>Reads approved pages again when they are due, one after the other.</summary>
internal sealed class KnowledgeWorker(IServiceScopeFactory scopes, ILogger<KnowledgeWorker> logger) : Hosting.QuietBackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            await Task.Delay(Interval, stoppingToken).ConfigureAwait(false);
            try
            {
                bool more;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    more = await scope.ServiceProvider.GetRequiredService<KnowledgeService>().CheckNextAsync(stoppingToken).ConfigureAwait(false);
                }
                while (more);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable (or not migrated yet): try again on the next tick.
                logger.LogDebug("Reading approved pages failed ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
