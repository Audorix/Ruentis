namespace Audorix.Ruentis.Contracts.V1.Administration;

/// <summary>What is protected in this installation and what is not (Phase 162).</summary>
public sealed record ProtectionResponse(IReadOnlyList<ProtectionItemResponse> Items);

/// <param name="Area"><c>browser</c>, <c>https_only</c>, <c>database</c>, <c>email</c>, <c>redis</c>, <c>secrets</c>, <c>files</c>, <c>disk</c> or <c>backups</c>.</param>
/// <param name="State"><c>protected</c>, <c>attention</c> (not protected) or <c>check</c> (Ruentis cannot tell or it depends).</param>
/// <param name="Reason">Why, as a code to translate.</param>
/// <param name="Days">Only with <c>https_only</c>: how long browsers remember it.</param>
/// <param name="ServerKeyId">The server key in use, to compare with the copy of the key file.</param>
public sealed record ProtectionItemResponse(string Area, string State, string Reason, int? Days = null, string? ServerKeyId = null);
