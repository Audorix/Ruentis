using System.Security.Cryptography;
using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Email;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Identity;

/// <summary>
/// Connects an organization's sign-in to an account that already exists (Phase 163, ADR-068). Whoever runs
/// the identity provider can name any address of the organization's domain, so the address alone never
/// connects it: the person has to be signed in the way they used until now, and agree.
/// </summary>
internal sealed class OrganizationSsoConnection(
    IDataProtectionProvider protection,
    TimeProvider time,
    OrganizationDomainService organizations,
    UserManager<RuentisUser> users,
    IUserProfileStore profiles,
    IEmailSender email,
    AccountEmailComposer composer,
    AuditService audit,
    IOptions<PublicUrlSettings> urls)
{
    /// <summary>Long enough to sign in first, also with a password reset.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private const int MaxTicketLength = 2048;

    private readonly IDataProtector _protector = protection.CreateProtector("Audorix.Ruentis.OrganizationSsoConnection.v1");

    public static string LoginProvider(Guid organizationId) => $"orgsso-{organizationId:N}";

    /// <param name="providerKey">Contains the issuer: a ticket is worth nothing for another identity provider.</param>
    public string CreateTicket(Guid userId, Guid organizationId, string providerKey) =>
        _protector.Protect($"{userId:N}|{organizationId:N}|{providerKey}|{time.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds()}");

    /// <summary>The organization a ticket is about; null when it is not for this person, too old or no longer possible.</summary>
    public async Task<OrganizationSsoSignInSettings?> FindOrganizationAsync(Guid userId, string? ticket, CancellationToken cancellationToken) =>
        (await ReadAsync(userId, ticket, cancellationToken).ConfigureAwait(false))?.Organization;

    public async Task<bool> ConnectAsync(Guid userId, string? ticket, CancellationToken cancellationToken)
    {
        if (await ReadAsync(userId, ticket, cancellationToken).ConfigureAwait(false) is not var (organization, providerKey)
            || await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false) is not { } user)
        {
            return false;
        }

        var provider = LoginProvider(organization.OrganizationId);
        if (await users.FindByLoginAsync(provider, providerKey).ConfigureAwait(false) is { } owner)
        {
            return owner.Id == userId; // Sent twice.
        }

        if (!(await users.AddLoginAsync(user, new UserLoginInfo(provider, providerKey, organization.OrganizationName)).ConfigureAwait(false)).Succeeded)
        {
            return false;
        }

        await audit.RecordAsync(AuditActions.OrganizationSsoConnected, userId, "organization", organization.OrganizationId.ToString(), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await TellAsync(user, organization.OrganizationName, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<(OrganizationSsoSignInSettings Organization, string ProviderKey)?> ReadAsync(Guid userId, string? ticket, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ticket) || ticket.Length > MaxTicketLength)
        {
            return null;
        }

        string[] parts;
        try
        {
            parts = _protector.Unprotect(ticket).Split('|');
        }
        catch (CryptographicException)
        {
            return null;
        }

        return parts.Length == 4
            && Guid.TryParseExact(parts[0], "N", out var owner) && owner == userId
            && Guid.TryParseExact(parts[1], "N", out var organizationId)
            && long.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out var expires) && time.GetUtcNow().ToUnixTimeSeconds() < expires
            && await organizations.GetSsoForSignInAsync(organizationId, cancellationToken).ConfigureAwait(false) is { } organization
                ? (organization, parts[2])
                : null;
    }

    private async Task TellAsync(RuentisUser user, string organizationName, CancellationToken cancellationToken)
    {
        if (await profiles.FindAsync(user.Id, cancellationToken).ConfigureAwait(false) is not { } profile || user.Email is null)
        {
            return;
        }

        try
        {
            await email.SendAsync(
                composer.OrganizationSsoConnected(user.Email, profile.DisplayName, profile.UiLanguage, organizationName, new Uri(urls.Value.BaseUri, "account?tab=security")),
                cancellationToken).ConfigureAwait(false);
        }
        catch (EmailDeliveryException)
        {
            // The connection is made and recorded; without email it still has to work.
        }
    }
}
