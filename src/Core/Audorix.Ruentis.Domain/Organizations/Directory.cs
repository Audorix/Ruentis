namespace Audorix.Ruentis.Domain.Organizations;

/// <summary>
/// The connection of an organization to its own directory, such as Microsoft Entra ID or Okta (Phase 164,
/// ADR-069). One per organization. Only a hash of its secret token is stored.
/// </summary>
public sealed class OrganizationDirectory
{
    private OrganizationDirectory(Guid organizationId, Guid createdByUserId, long createdAtTicks)
    {
        OrganizationId = organizationId;
        CreatedByUserId = createdByUserId;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid OrganizationId { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public long CreatedAtTicks { get; private set; }

    /// <summary>SHA-256 of the token, in hexadecimal. The token is random, so it needs no salt.</summary>
    public string TokenHash { get; private set; } = string.Empty;

    /// <summary>The token's last characters, to recognize it.</summary>
    public string TokenEnding { get; private set; } = string.Empty;

    public long? LastUsedAtTicks { get; private set; }

    /// <summary>Counts changes to groups and what they give (Phase 165); of two at the same time only one is saved.</summary>
    public long Revision { get; private set; }

    public void NextRevision() => Revision++;

    public static OrganizationDirectory Connect(Guid organizationId, Guid userId, DateTimeOffset nowUtc) =>
        new(Require.Id(organizationId), Require.Id(userId), Require.Utc(nowUtc).UtcTicks);

    /// <summary>The previous token stops working at once.</summary>
    public void UseToken(string hash, string ending) => (TokenHash, TokenEnding) = (hash, ending);
}

/// <summary>What a directory says about a person, kept as it was sent. Null: not sent.</summary>
public sealed record DirectoryPersonValues
{
    public string? UserName { get; init; }

    public string? ExternalId { get; init; }

    public string? Email { get; init; }

    public string? DisplayName { get; init; }

    public string? FormattedName { get; init; }

    public string? GivenName { get; init; }

    public string? FamilyName { get; init; }

    /// <summary>The name to show; the part before the @ when the directory sent none.</summary>
    public string? Name =>
        new[] { DisplayName, FormattedName, $"{GivenName} {FamilyName}", UserName?.Split('@')[0] }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim();

    /// <summary>The address that identifies the account: the work address, or a user name that is one.</summary>
    public string? Address => !string.IsNullOrWhiteSpace(Email) ? Email.Trim() : UserName?.Contains('@', StringComparison.Ordinal) == true ? UserName.Trim() : null;
}

/// <summary>A person a directory manages in an organization.</summary>
public sealed class DirectoryPerson
{
    public const int ValueMaxLength = 256;

    private DirectoryPerson(Guid id, Guid organizationId, long createdAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        CreatedAtTicks = createdAtTicks;
        UpdatedAtTicks = createdAtTicks;
    }

    /// <summary>What the directory knows the person by; not the account's id.</summary>
    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>The account; null while the person was never active.</summary>
    public Guid? UserId { get; private set; }

    public string? UserName { get; private set; }

    /// <summary>For comparing and for uniqueness; null once the person is removed.</summary>
    public string? NormalizedUserName { get; private set; }

    public string? ExternalId { get; private set; }

    public string? Email { get; private set; }

    public string? NormalizedEmail { get; private set; }

    public string? DisplayName { get; private set; }

    public string? FormattedName { get; private set; }

    public string? GivenName { get; private set; }

    public string? FamilyName { get; private set; }

    /// <summary>What the directory asked for last. The person can still have been removed by hand since.</summary>
    public bool IsActive { get; private set; }

    /// <summary>The account exists because of this directory; only then may the directory rename or disable it.</summary>
    public bool CreatedAccount { get; private set; }

    /// <summary>When the directory disabled the account. It enables it only if nobody disabled it for another reason since.</summary>
    public long? DisabledAccountAtMs { get; private set; }

    public long CreatedAtTicks { get; private set; }

    public long UpdatedAtTicks { get; private set; }

    /// <summary>Removed in the directory: no longer shown to it, but remembered in case the person returns.</summary>
    public bool IsRemoved { get; private set; }

    public DirectoryPersonValues Values => new()
    {
        UserName = UserName, ExternalId = ExternalId, Email = Email, DisplayName = DisplayName,
        FormattedName = FormattedName, GivenName = GivenName, FamilyName = FamilyName,
    };

    public static DirectoryPerson Create(Guid id, Guid organizationId, DirectoryPersonValues values, DateTimeOffset nowUtc)
    {
        var person = new DirectoryPerson(Require.Id(id), Require.Id(organizationId), Require.Utc(nowUtc).UtcTicks);
        person.Change(values, nowUtc);
        return person;
    }

    public static string Normalize(string value) => value.Trim().ToUpperInvariant();

    public void Change(DirectoryPersonValues values, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (string.IsNullOrWhiteSpace(values.UserName))
        {
            throw new DomainRuleException("directory_user_name_required", "userName is required.");
        }

        UserName = Check(values.UserName);
        NormalizedUserName = Normalize(values.UserName);
        ExternalId = Check(values.ExternalId);
        Email = Check(values.Email);
        NormalizedEmail = string.IsNullOrWhiteSpace(Email) ? null : Normalize(Email);
        DisplayName = Check(values.DisplayName);
        FormattedName = Check(values.FormattedName);
        GivenName = Check(values.GivenName);
        FamilyName = Check(values.FamilyName);
        UpdatedAtTicks = Require.Utc(nowUtc).UtcTicks;
    }

    public void Activate(Guid userId, bool createdAccount, DateTimeOffset nowUtc)
    {
        UserId = Require.Id(userId);
        CreatedAccount |= createdAccount;
        IsActive = true;
        DisabledAccountAtMs = null;
        UpdatedAtTicks = Require.Utc(nowUtc).UtcTicks;
    }

    public void Deactivate(DateTimeOffset? accountDisabledAtUtc, DateTimeOffset nowUtc)
    {
        IsActive = false;
        DisabledAccountAtMs = accountDisabledAtUtc?.ToUnixTimeMilliseconds();
        UpdatedAtTicks = Require.Utc(nowUtc).UtcTicks;
    }

    /// <summary>Takes over what is known about the same person from the time before they were removed.</summary>
    public void Continue(DirectoryPerson earlier)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        (UserId, CreatedAccount, DisabledAccountAtMs) = (earlier.UserId, earlier.CreatedAccount, earlier.DisabledAccountAtMs);
    }

    /// <summary>Forgets what the directory sent.</summary>
    public void Remove(DateTimeOffset nowUtc)
    {
        IsRemoved = true;
        (UserName, NormalizedUserName, ExternalId, Email, NormalizedEmail) = (null, null, null, null, null);
        (DisplayName, FormattedName, GivenName, FamilyName) = (null, null, null, null);
        UpdatedAtTicks = Require.Utc(nowUtc).UtcTicks;
    }

    private static string? Check(string? value) =>
        value is null || (value.Length <= ValueMaxLength && !value.Any(char.IsControl))
            ? value : throw new DomainRuleException("directory_value_invalid", $"Values can have at most {ValueMaxLength} characters and no control characters.");
}
