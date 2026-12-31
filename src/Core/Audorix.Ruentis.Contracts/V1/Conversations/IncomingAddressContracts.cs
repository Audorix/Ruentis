namespace Audorix.Ruentis.Contracts.V1.Conversations;

/// <param name="Name">Shown as the sender of its messages; at most 80 characters.</param>
public sealed record CreateIncomingAddressRequest(string? Name);

/// <summary>A secret web address that lets another system post in a channel (Phase 169).</summary>
/// <param name="Ending">The address's last characters, to tell addresses apart.</param>
public sealed record IncomingAddressResponse(Guid Id, string Name, string Ending, DateTimeOffset CreatedAtUtc, DateTimeOffset? LastUsedAtUtc);

/// <param name="Url">The whole address. It is shown only this once.</param>
public sealed record IncomingAddressSecretResponse(IncomingAddressResponse Address, string Url);
