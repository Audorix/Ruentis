using System.Security.Cryptography;
using System.Text.Json;
using Audorix.Ruentis.Application.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Audorix.Ruentis.PhonePush;

/// <summary>
/// What a server with its own credentials (Phase 74) and the push gateway (Phase 125) share: sending to phones through
/// Google and Apple. What a notification says is up to the caller.
/// </summary>
public static class PhonePushServices
{
    public static IServiceCollection AddPhonePush(this IServiceCollection services)
    {
        services.AddSingleton<FcmClient>();
        services.AddSingleton<ApnsClient>();
        // Without their loggers: the address of a request to Apple contains the phone's token.
        services.AddHttpClient(FcmClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15)).RemoveAllLoggers();
        services.AddHttpClient(ApnsClient.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestVersion = System.Net.HttpVersion.Version20;
        }).RemoveAllLoggers();
        return services;
    }

    /// <summary>Google or Apple out of reach, and unusable credentials, are a failed delivery and no error of the caller.</summary>
    internal static async Task<PushOutcome> TryAsync(Func<Task<PushOutcome>> send, string service, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return PushOutcome.Failed;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidOperationException or IOException or FormatException)
        {
            // Unusable credentials: every phone of the platform would fail the same way.
            logger.LogWarning("Push through {Service} failed: the credentials could not be used ({ExceptionType}).", service, ex.GetType().Name);
            return PushOutcome.Failed;
        }
    }

    /// <summary>Google and Apple limit the text that replaces an earlier notification to 64 characters; conversation ids fit.</summary>
    internal static string Collapse(string value) => value.Length <= 64 ? value : value[..64];
}
