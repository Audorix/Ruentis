using Audorix.Ruentis.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Audorix.Ruentis.FaultyModule;

/// <summary>Does something wrong in one place. Which one is the name of its folder; the id is the same.</summary>
public sealed class FaultyModule : RuentisModule
{
    private readonly string _fault = Path.GetFileName(Path.GetDirectoryName(typeof(FaultyModule).Assembly.Location)!);

    public FaultyModule() => ThrowFor("constructor");

    public override string Id => _fault == "wrong_id" ? "another" : _fault;

    public override IReadOnlyList<ModulePermission> Permissions =>
        [new(_fault == "permission" ? "Not Valid" : "use", ModulePermissionScope.Installation, new("Use it.", "Usarlo."))];

    public override IReadOnlyList<ModulePage> Pages =>
        _fault == "page" ? [new("page", new("Page", "Página"), "use", "../../appsettings.json")] : [];

    public override IReadOnlyList<Type> Workers => _fault == "worker" ? [typeof(FailingWorker)] : [];

    public override IReadOnlyList<ModuleTask> Tasks => _fault == "task" ? [new("run", typeof(FailingWorker))] : [];

    public override IReadOnlyList<ModuleAiUse> AiUses => _fault == "ai" ? [new(ModuleAiFunction.Assistants, new("Answers.", ""))] : [];

    public override ModuleWebsiteAssistant? WebsiteAssistant =>
        _fault switch
        {
            "website" => new(new("Answers.", "Responde."), typeof(FailingWorker)),
            "answers" => new(new("Answers wrongly.", "Responde mal."), typeof(FailingAssistant)),
            _ => null,
        };

    public override void AddServices(IServiceCollection services, IConfiguration settings)
    {
        services.AddSingleton(new Trace(_fault));
        ThrowFor("services");
        if (_fault == "hosted") services.AddHostedService<FailingHostedService>();
        if (_fault == "removes") services.RemoveAt(0);
        if (_fault == "validates") services.AddOptions<Trace>().Validate(_ => false).ValidateOnStart();
    }

    public override void MapRoutes(IEndpointRouteBuilder routes)
    {
        ThrowFor("routes");
        routes.MapGet("/", () => "ok").WithName("GetApiMetadata"); // The name of an address of the server.
        routes.MapGet("/open", () => "ok").AllowAnonymous();
        routes.MapPost("/change", () => "ok");
        if (_fault == "address") routes.MapGet("/{id}", (FailingWorker body, HttpContext http) => "GET without a body");
    }

    public override Task<bool> NeedsDatabaseUpdateAsync(IServiceProvider services, IModuleDatabase database, CancellationToken cancellationToken)
    {
        ThrowFor("database");
        return Task.FromResult(_fault == "outdated");
    }

    public override Task UpdateDatabaseAsync(IServiceProvider services, IModuleDatabase database, CancellationToken cancellationToken) =>
        throw new TaskCanceledException("Changing the tables failed.");

    private void ThrowFor(string fault)
    {
        if (_fault == fault) throw new InvalidOperationException($"Fault: {fault}.");
    }
}

/// <summary>Shows in the tests which modules added their services.</summary>
public sealed class Trace(string fault)
{
    public string Fault { get; } = fault;
}

public sealed class FailingWorker : IModuleWorker
{
    public Task RunAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("The worker failed.");
}

public sealed class FailingHostedService : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("This would stop the server.");

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Does what the last message says.</summary>
public sealed class FailingAssistant : IModuleWebsiteAssistant
{
    public async Task<ModuleWebsiteReply> AnswerAsync(ModuleWebsiteQuestion question, CancellationToken cancellationToken)
    {
        switch (question.Messages[^1].Text)
        {
            case "slow":
                await Task.Delay(Timeout.Infinite, CancellationToken.None); // Does not listen.
                break;
            case "long":
                return ModuleWebsiteReply.Answer(new string('x', 5000));
            case "empty":
                return ModuleWebsiteReply.Answer("  ");
            case "null":
                return null!;
            case "wait":
                // Until the test says so with a file, however slow the computer is.
                while (!File.Exists(Path.Combine(Path.GetDirectoryName(typeof(FaultyModule).Assembly.Location)!, "answer-now")))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
                }

                return ModuleWebsiteReply.Answer("Too late.");
            case "who":
                return ModuleWebsiteReply.Answer($"{question.Visitor.CustomerId ?? "nobody"} {string.Join(", ", question.Visitor.Details.Select(d => $"{d.Key}={d.Value}"))} {question.Language} {question.IsTest} {question.Messages.Count}");
            case "fail":
                throw new InvalidOperationException("The visitor wrote: secret.");
        }

        return ModuleWebsiteReply.Answer("Answer: " + question.Messages[^1].Text);
    }
}
