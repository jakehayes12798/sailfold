using System.Net;
using System.Net.Sockets;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>
/// The trust boundary for the hub address (ADR-0023). A caller can only pick an origin the operator approved, and every
/// connection re-checks the address the name resolves to, so a changed or hostile DNS answer cannot redirect the token.
/// </summary>
public static class HomeAssistantAddress
{
    private static readonly IPAddress CloudMetadataV6 = IPAddress.Parse("fd00:ec2::254");

    /// <summary>Checks an address and reduces it to <c>scheme://host[:port]</c>.</summary>
    /// <param name="value">The address, such as <c>http://homeassistant.local:8123/</c>.</param>
    /// <returns>The normalized origin.</returns>
    /// <exception cref="ArgumentException">It is not a plain http or https origin.</exception>
    public static string NormalizeOrigin(string value)
    {
        if (
            !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length > 0
            || uri.AbsolutePath != "/"
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
        )
            throw new ArgumentException(
                "The Home Assistant address must be only a scheme, host and optional port, such as http://homeassistant.local:8123, with no path, query or user name. Correct it and try again."
            );
        return uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
    }

    /// <summary>Picks the approved origin a caller asked for.</summary>
    /// <param name="requested">The caller's address, or null to use the only approved one.</param>
    /// <param name="approved">The operator-approved origins.</param>
    /// <returns>The approved origin.</returns>
    /// <exception cref="ArgumentException">The address is invalid, not approved, or needed because several are approved.</exception>
    public static string Approve(string? requested, IReadOnlyList<string> approved)
    {
        if (string.IsNullOrWhiteSpace(requested))
            return approved.Count == 1
                ? approved[0]
                : throw new ArgumentException(
                    $"Several Home Assistant addresses are approved. Pass baseUrl as one of: {string.Join(", ", approved)}."
                );
        var origin = NormalizeOrigin(requested);
        return approved.Contains(origin, StringComparer.Ordinal)
            ? origin
            : throw new ArgumentException(
                $"'{origin}' is not an approved Home Assistant address, so no request was sent to it. Approved: {string.Join(", ", approved)}. The host operator adds addresses in {SmartHomeOptions.Section}:AllowedOrigins and restarts the gateway."
            );
    }

    /// <summary>
    /// Decides whether a resolved address may be contacted. Plain http is allowed only on the local or private network, because the
    /// token would otherwise cross the internet unencrypted. Unspecified, broadcast, multicast and cloud-metadata addresses are
    /// never allowed.
    /// </summary>
    /// <param name="address">The resolved address.</param>
    /// <param name="scheme"><c>http</c> or <c>https</c>.</param>
    /// <returns>True when a connection may be opened.</returns>
    public static bool IsAllowed(IPAddress address, string scheme)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (
            address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.Broadcast)
            || address.Equals(CloudMetadataV6)
        )
            return false;
        bool isPrivate;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            // 169.254.0.0/16 holds the cloud metadata service; 0.0.0.0/8 and 224.0.0.0/3 are not hosts.
            if (b[0] == 0 || b[0] >= 224 || (b[0] == 169 && b[1] == 254))
                return false;
            isPrivate =
                b[0] is 10 or 127
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                // Carrier-grade NAT range, which Tailscale uses.
                || (b[0] == 100 && b[1] is >= 64 and <= 127);
        }
        else
        {
            if (address.IsIPv6Multicast)
                return false;
            isPrivate =
                IPAddress.IsLoopback(address)
                || address.IsIPv6LinkLocal
                || address.IsIPv6UniqueLocal;
        }
        return isPrivate || scheme == Uri.UriSchemeHttps;
    }

    /// <summary>
    /// The one way a connection to the hub is made, for reading and for the live subscription: no redirects, proxies or cookies,
    /// and every new connection checks the address the name resolves to.
    /// </summary>
    /// <param name="resolve">Overrides name resolution, for tests.</param>
    /// <returns>The handler.</returns>
    internal static SocketsHttpHandler CreateHandler(
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve
    )
    {
        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            // A fresh connection now and then makes a changed address be resolved and checked again.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        sockets.ConnectCallback = async (context, ct) =>
            await ConnectAsync(
                context.DnsEndPoint,
                // A WebSocket is held to the same rule as the http or https origin it was made from.
                context.InitialRequestMessage.RequestUri!.Scheme switch
                {
                    "ws" => Uri.UriSchemeHttp,
                    "wss" => Uri.UriSchemeHttps,
                    var other => other,
                },
                resolve,
                ct
            );
        return sockets;
    }

    /// <summary>Resolves the host and opens a socket to the first allowed address.</summary>
    /// <param name="endpoint">The host and port being connected to.</param>
    /// <param name="scheme">The request scheme.</param>
    /// <param name="resolve">Resolves a host name; the default is the system resolver (which handles <c>.local</c> names).</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>A connected stream.</returns>
    /// <exception cref="HomeAssistantException">The name did not resolve, resolved only to refused addresses, or nothing answered.</exception>
    public static async Task<Stream> ConnectAsync(
        DnsEndPoint endpoint,
        string scheme,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve,
        CancellationToken ct
    )
    {
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(endpoint.Host, out var literal)
                ? [literal]
                : await (resolve ?? Dns.GetHostAddressesAsync)(endpoint.Host, ct);
        }
        catch (SocketException ex)
        {
            throw new HomeAssistantException(
                HomeAssistantFailure.Unreachable,
                $"The Home Assistant host name '{endpoint.Host}' could not be resolved ({ex.SocketErrorCode}). Check that the hub is running and on the same network, or approve its IP address instead.",
                ex
            );
        }
        var allowed = addresses.Where(a => IsAllowed(a, scheme)).ToArray();
        if (allowed.Length == 0)
            throw new HomeAssistantException(
                HomeAssistantFailure.Refused,
                $"'{endpoint.Host}' did not resolve to an address Sailfold may contact over {scheme}, so nothing was sent. Plain http is allowed only to private or local addresses; use https for any other."
            );
        Exception? last = null;
        foreach (var address in allowed)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
            };
            try
            {
                await socket.ConnectAsync(address, endpoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException ex)
            {
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new HomeAssistantException(
            HomeAssistantFailure.Unreachable,
            $"Home Assistant did not answer at '{endpoint.Host}' port {endpoint.Port}. Check that the hub is running and reachable from the Sailfold PC.",
            last
        );
    }
}
