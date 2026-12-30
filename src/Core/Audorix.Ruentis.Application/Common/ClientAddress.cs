using System.Net;

namespace Audorix.Ruentis.Application.Common;

/// <summary>Who a limit per address counts for (Phase 163).</summary>
public static class ClientAddress
{
    /// <summary>
    /// The address itself, or for IPv6 its network: one connection has 2^64 addresses of its own, so a limit
    /// per address would be none.
    /// </summary>
    public static string? Key(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    public static string? Key(string? address) => IPAddress.TryParse(address, out var parsed) ? Key(parsed) : address;
}
