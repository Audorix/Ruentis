namespace Audorix.Ruentis.PushGateway;

/// <summary>
/// Bound from <c>Gateway</c>. The credentials of the published app are in <c>Notifications:Fcm</c> and
/// <c>Notifications:Apns</c>, as on a server that has its own.
/// </summary>
internal sealed class GatewaySettings
{
    public const string SectionName = "Gateway";

    /// <summary>The SQLite file with the registered servers.</summary>
    public string DatabasePath { get; set; } = "data/push-gateway.db";

    /// <summary>Whether servers that are not known yet can register.</summary>
    public bool AllowRegistration { get; set; } = true;

    /// <summary>New servers from one address in a day. Every organization on one hosted network counts together.</summary>
    public int RegistrationsPerAddressPerDay { get; set; } = 20;

    public int NotificationsPerMinute { get; set; } = 3_000;

    public int NotificationsPerDay { get; set; } = 200_000;

    /// <summary>To one phone, from all servers together.</summary>
    public int NotificationsPerPhonePerMinute { get; set; } = 120;

    /// <summary>Phones of one server that get notifications without a plan. Null counts them only; the number is not decided yet.</summary>
    public int? PhoneLimit { get; set; }

    /// <summary>
    /// Reverse proxies whose <c>X-Forwarded-For</c> is believed, as addresses or networks (<c>172.18.0.0/16</c>). Without them
    /// the address of the connection counts.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(DatabasePath))
        {
            errors.Add("Gateway:DatabasePath is required.");
        }

        if (NotificationsPerMinute < GatewayEndpoints.MaxBatch || NotificationsPerDay < GatewayEndpoints.MaxBatch)
        {
            errors.Add($"Gateway:NotificationsPerMinute and NotificationsPerDay must be at least {GatewayEndpoints.MaxBatch}, the size of one request.");
        }

        if (RegistrationsPerAddressPerDay < 1 || NotificationsPerPhonePerMinute < 1 || PhoneLimit < 1)
        {
            errors.Add("Gateway: RegistrationsPerAddressPerDay, NotificationsPerPhonePerMinute and PhoneLimit must be at least 1.");
        }

        if (TrustedProxies.Any(p => !System.Net.IPNetwork.TryParse(p, out _) && !System.Net.IPAddress.TryParse(p, out _)))
        {
            errors.Add("Gateway:TrustedProxies must be addresses or networks, such as 10.0.0.5 or 172.18.0.0/16.");
        }

        return errors;
    }
}
