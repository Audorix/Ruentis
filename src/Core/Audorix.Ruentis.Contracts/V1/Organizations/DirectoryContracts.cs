namespace Audorix.Ruentis.Contracts.V1.Organizations;

/// <param name="Address">What to enter in the directory (its "Tenant URL" or "SCIM connector base URL").</param>
/// <param name="TokenEnding">The token's last characters; null when no directory is connected.</param>
/// <param name="LastUsedAtUtc">When the directory was last here; null when never.</param>
/// <param name="People">Active members the directory manages.</param>
/// <param name="HasVerifiedDomain">A directory can be connected only with a verified domain.</param>
/// <param name="CanCreateAccounts">False while registration is closed on this installation: only people who have an account can be added.</param>
public sealed record OrganizationDirectoryResponse(
    bool Connected, string Address, string? TokenEnding, DateTimeOffset? ConnectedAtUtc, DateTimeOffset? LastUsedAtUtc,
    int People, bool HasVerifiedDomain, bool CanCreateAccounts);

/// <param name="Token">In this answer only; just a hash of it is stored.</param>
public sealed record OrganizationDirectoryTokenResponse(OrganizationDirectoryResponse Directory, string Token);
