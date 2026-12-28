using Audorix.Ruentis.Api.Hosting;

return await RuentisProgram.RunAsync(args).ConfigureAwait(false);

/// <summary>Entry point; public so integration tests can use <c>WebApplicationFactory&lt;Program&gt;</c>.</summary>
public partial class Program;
