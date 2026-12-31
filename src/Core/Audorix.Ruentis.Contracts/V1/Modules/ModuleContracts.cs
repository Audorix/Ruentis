namespace Audorix.Ruentis.Contracts.V1.Modules;

/// <param name="Pages">Administration pages that the signed-in person may open.</param>
/// <param name="OrganizationPermissions">What modules add to the roles of an organization.</param>
public sealed record ModulesResponse(IReadOnlyList<ModulePageResponse> Pages, IReadOnlyList<ModulePermissionResponse> OrganizationPermissions);

/// <param name="Script">Address of a JavaScript module that exports <c>mount(element, context)</c>.</param>
/// <param name="Style">Address of a style sheet, or null.</param>
public sealed record ModulePageResponse(string Module, string Name, string Title, string Script, string? Style);

public sealed record ModulePermissionResponse(string Key, string Description);

/// <param name="State"><c>running</c>, <c>starting</c>, <c>needs_database_update</c>, <c>database_error</c> or <c>failed</c>.</param>
/// <param name="Problem">Why it failed: <c>manifest</c>, <c>version</c>, <c>duplicate</c>, <c>load</c>, <c>definition</c>, <c>services</c> or <c>routes</c>. The server's log has the details.</param>
public sealed record InstalledModuleResponse(string Id, string Name, string Version, string State, string? Problem);
