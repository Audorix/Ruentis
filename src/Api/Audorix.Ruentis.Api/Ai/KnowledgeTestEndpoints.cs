using System.Text.Json;
using Audorix.Ruentis.Api.Endpoints;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Contracts.V1.Ai;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.Api.Ai;

/// <summary>Test questions for answers from approved knowledge (Phase 99, ADR-090).</summary>
internal static class KnowledgeTestEndpoints
{
    public static RouteGroupBuilder MapKnowledgeTestEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/organizations/{organizationId:guid}/knowledge/tests").RequireAuthorization().WithTags("AI");
        group.MapGet("", async (Guid organizationId, HttpContext http, KnowledgeTestService service, CancellationToken ct) =>
            TypedResults.Ok(await GetAsync(http, service, organizationId, ct)))
            .WithSummary("The test questions for answers from approved knowledge, and how the last runs went (owners and administrators).");
        group.MapPost("", async (Guid organizationId, SaveKnowledgeTestRequest request, HttpContext http, KnowledgeTestService service, CancellationToken ct) =>
        {
            await service.AddAsync(http.User.RequireUserId(), organizationId, request.Question, request.Expected, ct);
            return TypedResults.Ok(await GetAsync(http, service, organizationId, ct));
        }).WithSummary("Adds a question with what the answer has to say. An organization has at most 50.");
        group.MapPut("/{questionId:guid}", async (Guid organizationId, Guid questionId, SaveKnowledgeTestRequest request, HttpContext http, KnowledgeTestService service, CancellationToken ct) =>
        {
            await service.ChangeAsync(http.User.RequireUserId(), organizationId, questionId, request.Question, request.Expected, ct);
            return TypedResults.Ok(await GetAsync(http, service, organizationId, ct));
        }).WithSummary("Changes a question. Earlier runs stay as they were.");
        group.MapDelete("/{questionId:guid}", async (Guid organizationId, Guid questionId, HttpContext http, KnowledgeTestService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), organizationId, questionId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Deletes a question. Earlier runs keep it.");
        group.MapPost("/runs", async (Guid organizationId, StartKnowledgeTestRequest request, HttpContext http, KnowledgeTestService service, CancellationToken ct) =>
        {
            await service.StartAsync(http.User.RequireUserId(), organizationId, request.Language, ct);
            return TypedResults.Accepted((string?)null, await GetAsync(http, service, organizationId, ct));
        }).WithSummary("Asks all questions in the background, one after the other, and compares the answers with what was expected. Counts toward the monthly limit.");
        group.MapGet("/runs/{runId:guid}", async (Guid organizationId, Guid runId, HttpContext http, KnowledgeTestService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListResultsAsync(http.User.RequireUserId(), organizationId, runId, ct)).Select(r => new KnowledgeTestResultResponse(
                r.Result.Question, r.Result.Expected, Name(r.Result.Verdict), r.Before is { } before ? Name(before) : null, r.Result.Answer,
                r.Result.Verdict == KnowledgeVerdict.Failed ? null : r.Result.Reason, r.Result.Verdict == KnowledgeVerdict.Failed ? r.Result.Reason : null, r.Result.Erased)).ToList()))
            .WithSummary("The answers of one run, each compared with the run before.");
        group.MapPost("/runs/{runId:guid}/cancel", async (Guid organizationId, Guid runId, HttpContext http, KnowledgeTestService service, CancellationToken ct) =>
        {
            await service.CancelAsync(http.User.RequireUserId(), organizationId, runId, ct);
            return TypedResults.Ok(await GetAsync(http, service, organizationId, ct));
        }).WithSummary("Stops a run. What was asked already stays.");
        return v1;
    }

    private static string Name(KnowledgeVerdict verdict) => JsonNamingPolicy.CamelCase.ConvertName(verdict.ToString());

    private static async Task<KnowledgeTestsResponse> GetAsync(HttpContext http, KnowledgeTestService service, Guid organizationId, CancellationToken ct)
    {
        var view = await service.GetAsync(http.User.RequireUserId(), organizationId, ct);
        return new KnowledgeTestsResponse(
            view.Questions.Select(q => new KnowledgeTestQuestionResponse(q.Id, q.Question, q.Expected)).ToList(),
            view.Runs.Select(r => new KnowledgeTestRunResponse(
                r.Run.Id, r.Running ? "running" : r.Asked == r.Total ? "done" : "stopped", new DateTimeOffset(r.Run.StartedAtTicks, TimeSpan.Zero),
                r.Run.Model, r.Run.Sources, r.Total, r.Asked, r.Right, r.Failed, r.Run.ErrorCode)).ToList(),
            view.Reason, AiEndpoints.ToReceiver(view.Provider));
    }
}
