using System.Net;
using System.Net.Sockets;

namespace App.Core.Network;

public static class OutboundNetworkGuard
{
    public static async Task<string?> ValidateOutboundUriAsync(
        Uri? uri,
        bool requireHttps = false,
        bool allowPrivateNetwork = false,
        CancellationToken cancellationToken = default
    )
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return "URL must be a valid absolute HTTP/HTTPS address.";
        }

        if (requireHttps)
        {
            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                return "Only HTTPS URLs are permitted.";
            }
        }
        else if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return "URLs must use http:// or https://.";
        }

        var host = uri.DnsSafeHost.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host))
        {
            return "Target hostname cannot be empty.";
        }

        if (allowPrivateNetwork)
        {
            // Still guard cloud link-local metadata IP (169.254.169.254 / fd00:ec2::254) even on LAN opt-in
            if (
                IPAddress.TryParse(host, out var allowedCheckIp)
                && IsLinkLocalOrMetadataIp(allowedCheckIp)
            )
            {
                return "Cloud metadata and link-local addresses are not permitted.";
            }

            return null;
        }

        if (
            host == "localhost"
            || host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
        )
        {
            return "Local or internal hosts are not permitted.";
        }

        if (IPAddress.TryParse(host, out var literalIp))
        {
            return IsPrivateOrReservedIp(literalIp)
                ? "Private, loopback, or link-local IP addresses are not permitted."
                : null;
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            if (addresses.Any(IsPrivateOrReservedIp))
            {
                return $"Host '{uri.DnsSafeHost}' resolves to a restricted IP address.";
            }
        }
        catch (SocketException)
        {
            // Let HTTP client surface DNS failure cleanly unless private resolution detected
        }

        return null;
    }

    public static bool IsLinkLocalOrMetadataIp(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 169 && bytes[1] == 254;
        }

        return address.IsIPv6LinkLocal;
    }

    public static bool IsPrivateOrReservedIp(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] switch
            {
                0 => true,
                10 => true,
                100 when bytes[1] >= 64 && bytes[1] <= 127 => true,
                127 => true,
                169 when bytes[1] == 254 => true,
                172 when bytes[1] >= 16 && bytes[1] <= 31 => true,
                192 when bytes[1] == 168 => true,
                _ => false,
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (
                address.Equals(IPAddress.IPv6Any)
                || address.Equals(IPAddress.IPv6Loopback)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast
            )
            {
                return true;
            }

            var bytes = address.GetAddressBytes();
            if ((bytes[0] & 0xfe) == 0xfc)
            {
                return true;
            }
        }

        return false;
    }
}
