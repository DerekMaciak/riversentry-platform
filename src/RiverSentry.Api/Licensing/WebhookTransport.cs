using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace RiverSentry.Api.Licensing;

public interface IHostResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct);
}

public sealed class DnsHostResolver : IHostResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct) => Dns.GetHostAddressesAsync(host, ct);
}

/// <summary>
/// Where the server may send a customer's webhook: https, to an address on the public internet. Nothing
/// inside the server's own network, and no metadata service, however the name resolves.
/// </summary>
public static class WebhookAddress
{
    public const string NotAllowed = "The address is not on the public internet";

    private static readonly IPNetwork[] Blocked =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
            "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15",
            "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
            "168.63.129.16/32", // Azure's host service
            // Inside global IPv6, but not ordinary destinations: 6to4 and Teredo carry an IPv4 address.
            "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20"
        }.Select(IPNetwork.Parse)
    ];

    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !GlobalV6.Contains(address)) return false;
        return !Blocked.Any(network => network.BaseAddress.AddressFamily == address.AddressFamily
            && network.Contains(address));
    }

    /// <summary>Null when the address may be used.</summary>
    public static async Task<string?> RefusalAsync(string value, IHostResolver resolver, CancellationToken ct)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            return "The address must start with https://";
        if (url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0)
            return "The address cannot carry a user name, password, query or #: deliveries are signed instead.";
        if (url.Port is not (443 or 8443)) return "The port must be 443 or 8443.";
        try
        {
            var addresses = await AddressesAsync(url.IdnHost, resolver, ct);
            return addresses.Length > 0 && addresses.All(IsPublic) ? null : NotAllowed + ".";
        }
        catch (SocketException)
        {
            return "The host name could not be found.";
        }
    }

    private static async Task<IPAddress[]> AddressesAsync(string host, IHostResolver resolver, CancellationToken ct) =>
        IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await resolver.ResolveAsync(host, ct);

    /// <summary>
    /// Connects only after checking what the name resolves to now, and to that address: a name that has
    /// been pointed inwards since it was registered gets nothing.
    /// </summary>
    public static async ValueTask<Stream> ConnectAsync(
        IHostResolver resolver, DnsEndPoint target, CancellationToken ct)
    {
        var addresses = await AddressesAsync(target.Host, resolver, ct);
        if (addresses.Length == 0 || !addresses.All(IsPublic)) throw new HttpRequestException(NotAllowed);

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, target.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

public static class WebhookTransport
{
    public const string SignatureHeader = "RiverSentry-Signature";

    /// <summary>No redirects (they could lead inwards), and no proxy (it would connect for us, unchecked).</summary>
    public static SocketsHttpHandler CreateHandler(IHostResolver resolver) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        ConnectCallback = (context, ct) => WebhookAddress.ConnectAsync(resolver, context.DnsEndPoint, ct)
    };

    /// <summary>"t={unix seconds},v1={hex HMAC-SHA256 of "t.body" keyed with the signing secret}".</summary>
    public static string Signature(string secret, long unixSeconds, string body)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{unixSeconds}.{body}"));
        return $"t={unixSeconds},v1={Convert.ToHexString(mac).ToLowerInvariant()}";
    }
}
