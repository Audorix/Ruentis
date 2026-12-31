using System.Security.Cryptography;
using System.Text;
using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Email;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Domain.Sessions;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Sessions;

/// <summary>Persistence port for the devices people signed in on.</summary>
public interface IDeviceStore
{
    Task<UserDevice?> FindAsync(Guid userId, string secretHash, CancellationToken cancellationToken);

    /// <summary>The person's devices with a <see cref="UserDevice.RememberedAtUtc"/>, also when that is long ago.</summary>
    Task<IReadOnlyList<UserDevice>> ListRememberedAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Whether the person has a device or a session, also an ended one.</summary>
    Task<bool> HasSignedInBeforeAsync(Guid userId, CancellationToken cancellationToken);

    void Add(UserDevice device);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Deletes devices nobody signed in on since <paramref name="cutoff"/>.</summary>
    Task<int> PurgeUnusedAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}

/// <param name="Secret">For the device's cookie.</param>
/// <param name="IsNew">The person never signed in on this device before.</param>
public sealed record DeviceSignIn(Guid DeviceId, string Secret, bool IsNew);

/// <summary>
/// The devices a person signs in on (Phase 157). A sign-in on a new one is told by email. After a code,
/// a device can be remembered, so signing in there only needs the password for
/// <see cref="AccountSettings.RememberedDeviceDays"/>.
/// </summary>
public sealed class DeviceService(
    IDeviceStore store,
    IUserAccountManager accounts,
    IUserProfileStore profiles,
    IEmailSender email,
    AccountEmailComposer composer,
    IOptions<PublicUrlSettings> urls,
    IOptionsSnapshot<AccountSettings> settings,
    TimeProvider time)
{
    /// <summary>Browsers keep a cookie for at most 400 days, so an older device can no longer prove itself.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(400);

    /// <summary>A mail server that does not answer must not keep the person from signing in.</summary>
    private static readonly TimeSpan EmailWait = TimeSpan.FromSeconds(2);

    /// <summary>A slow mail server gets this long, while the person is already signed in (Phase 172).</summary>
    private static readonly TimeSpan EmailTimeLimit = TimeSpan.FromMinutes(1);

    /// <summary>The first sign-in to a new account is not news.</summary>
    private static readonly TimeSpan NewAccount = TimeSpan.FromDays(30);

    private const int SecretBytes = 32;

    /// <summary>Whether the person gave a code on this device lately and asked to be remembered.</summary>
    public async Task<bool> IsRememberedAsync(Guid userId, string? secret, CancellationToken cancellationToken) =>
        await FindAsync(userId, secret, cancellationToken).ConfigureAwait(false) is { } device
        && device.IsRemembered(settings.Value.RememberedDeviceDays, time.GetUtcNow());

    /// <summary>Records a sign-in before its session starts, and tells the person when the device is new.</summary>
    /// <param name="secret">From the device's cookie, if it has one.</param>
    /// <param name="remember">Only after a code: do not ask for one here for a while.</param>
    public async Task<DeviceSignIn> RecordSignInAsync(Guid userId, string? secret, string description, bool remember, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var device = await FindAsync(userId, secret, cancellationToken).ConfigureAwait(false);
        var isNew = device is null;
        var tell = isNew && settings.Value.NewDeviceEmail && !await IsFirstSignInAsync(userId, now, cancellationToken).ConfigureAwait(false);
        if (device is null)
        {
            secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SecretBytes));
            device = UserDevice.Create(Guid.CreateVersion7(now), userId, Hash(secret), description, now);
            store.Add(device);
        }
        else
        {
            device.SignedIn(description, now);
        }

        if (remember && settings.Value.RememberedDeviceDays > 0)
        {
            device.Remember(now);
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tell)
        {
            await TellAsync(userId, device, cancellationToken).ConfigureAwait(false);
        }

        return new DeviceSignIn(device.Id, secret!, isNew);
    }

    /// <summary>The devices that are not asked for a code now, last used first.</summary>
    public async Task<IReadOnlyList<UserDevice>> ListRememberedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return (await store.ListRememberedAsync(userId, cancellationToken).ConfigureAwait(false))
            .Where(d => d.IsRemembered(settings.Value.RememberedDeviceDays, now)).OrderByDescending(d => d.LastSignInAtUtc).ToList();
    }

    /// <summary>Asks for a code again on one device. It stays known, and its session goes on.</summary>
    public async Task ForgetAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        if (!await TryForgetAsync(userId, deviceId, cancellationToken).ConfigureAwait(false))
        {
            throw new ResourceNotFoundException("device_not_found");
        }
    }

    /// <summary>False when the device is not remembered or belongs to somebody else.</summary>
    public async Task<bool> TryForgetAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        if ((await store.ListRememberedAsync(userId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(d => d.Id == deviceId) is not { } device)
        {
            return false;
        }

        device.Forget();
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Asks for a code again on every device except <paramref name="keepDeviceId"/>.</summary>
    public async Task ForgetAllAsync(Guid userId, Guid? keepDeviceId, CancellationToken cancellationToken)
    {
        var devices = await store.ListRememberedAsync(userId, cancellationToken).ConfigureAwait(false);
        foreach (var device in devices.Where(d => d.Id != keepDeviceId))
        {
            device.Forget();
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<UserDevice?> FindAsync(Guid userId, string? secret, CancellationToken cancellationToken) =>
        secret is { Length: SecretBytes * 2 } ? await store.FindAsync(userId, Hash(secret), cancellationToken).ConfigureAwait(false) : null;

    private async Task<bool> IsFirstSignInAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await profiles.FindAsync(userId, cancellationToken).ConfigureAwait(false) is { } profile
        && now - profile.CreatedAtUtc < NewAccount
        && !await store.HasSignedInBeforeAsync(userId, cancellationToken).ConfigureAwait(false);

    private static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(secret)));

    private async Task TellAsync(Guid userId, UserDevice device, CancellationToken cancellationToken)
    {
        var account = await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        var profile = await profiles.FindAsync(userId, cancellationToken).ConfigureAwait(false);
        if (account is null || profile is null)
        {
            return;
        }

        // Composed here: the sending may outlast the request, and must not need anything that ends with it.
        var message = composer.NewDevice(account.Email, profile.DisplayName, profile.UiLanguage, device.Description, device.CreatedAtUtc, new Uri(urls.Value.BaseUri, "account?tab=sessions"));
        await Task.WhenAny(SendAsync(message), Task.Delay(EmailWait, cancellationToken)).ConfigureAwait(false);
    }

    private async Task SendAsync(EmailMessage message)
    {
        using var limit = new CancellationTokenSource(EmailTimeLimit);
        try
        {
            await email.SendAsync(message, limit.Token).ConfigureAwait(false);
        }
        catch (EmailDeliveryException)
        {
            // Signing in still has to work without email.
        }
        catch (OperationCanceledException)
        {
            // The mail server did not answer in time.
        }
    }
}
