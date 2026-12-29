using System.Net;
using System.Net.Security;
using System.Net.Sockets;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>
/// The trust boundary for the hub address (ADR-0023). A caller can only pick an origin the operator approved, and every
/// connection re-checks the address the name resolves to, so a changed or hostile DNS answer cannot redirect the token.
/// </summary>
public static class HomeAssistantAddress
{
    private const string HowToServeHttps =
        "Serve the hub over https, for example with Tailscale Serve (run 'tailscale serve --bg 8123' on the hub's machine), then set its https address in "
        + SmartHomeOptions.Section
        + ":AllowedOrigins and restart the gateway (docs/smart-home.md).";

    private static readonly IPAddress CloudMetadataV6 = IPAddress.Parse("fd00:ec2::254");

    /// <summary>Checks an address and reduces it to <c>https://host[:port]</c>.</summary>
    /// <param name="value">The address, such as <c>https://homeassistant.example.ts.net/</c>.</param>
    /// <returns>The normalized origin.</returns>
    /// <exception cref="ArgumentException">It is not a plain https origin.</exception>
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
                "The Home Assistant address must be only a scheme, host and optional port, such as https://homeassistant.example.ts.net, with no path, query or user name. Correct it and try again."
            );
        var origin = uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
        return uri.Scheme == Uri.UriSchemeHttps
            ? origin
            : throw new ArgumentException(
                $"Sailfold connects to Home Assistant only over https, and '{origin}' is plain http. {HowToServeHttps}"
            );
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
    /// Re-checks the address of a saved connection before anything is sent to it, because the approval can be withdrawn after
    /// connecting and a connection saved by an earlier version may use plain http.
    /// </summary>
    /// <param name="origin">The saved connection's origin.</param>
    /// <param name="approved">The operator-approved origins.</param>
    /// <exception cref="ArgumentException">The saved address is plain http, or is no longer approved.</exception>
    public static void RequireSavedOrigin(string origin, IReadOnlyList<string> approved)
    {
        // Changing the setting cannot repair a saved http address, so this says to connect again instead.
        if (origin.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(
                $"The saved Home Assistant connection uses the plain http address '{origin}', and Sailfold connects only over https, so nothing was sent to it. The owner must connect again with start_home_assistant_connection at the approved https address ({string.Join(", ", approved)}), enter a new long-lived access token and choose the entities again. Delete the old token in Home Assistant, because it was sent over plain http."
            );
        Approve(origin, approved);
    }

    /// <summary>
    /// Decides whether a resolved address may be contacted. Unspecified, broadcast, multicast, link-local IPv4 and
    /// cloud-metadata addresses are never allowed.
    /// </summary>
    /// <param name="address">The resolved address.</param>
    /// <returns>True when a connection may be opened.</returns>
    public static bool IsAllowed(IPAddress address)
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
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return !address.IsIPv6Multicast;
        var b = address.GetAddressBytes();
        // 169.254.0.0/16 holds the cloud metadata service; 0.0.0.0/8 and 224.0.0.0/3 are not hosts.
        return !(b[0] == 0 || b[0] >= 224 || (b[0] == 169 && b[1] == 254));
    }

    /// <summary>
    /// The one way a connection to the hub is made, for reading and for the live subscription: no redirects, proxies or cookies,
    /// and every new connection checks the address the name resolves to.
    /// </summary>
    /// <param name="resolve">Overrides name resolution, for tests.</param>
    /// <param name="certificateCheck">Overrides certificate validation, for tests; null keeps the system's.</param>
    /// <returns>The handler.</returns>
    internal static SocketsHttpHandler CreateHandler(
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve,
        RemoteCertificateValidationCallback? certificateCheck = null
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
        if (certificateCheck is not null)
            sockets.SslOptions.RemoteCertificateValidationCallback = certificateCheck;
        sockets.ConnectCallback = async (context, ct) =>
            await ConnectAsync(
                context.DnsEndPoint,
                // A WebSocket is held to the same rule as the https origin it was made from.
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
    /// <param name="scheme">The request scheme; anything but <c>https</c> is refused.</param>
    /// <param name="resolve">Resolves a host name; the default is the system resolver (which handles <c>.local</c> names).</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>A connected stream.</returns>
    /// <exception cref="HomeAssistantException">The request is not https, the name did not resolve or resolved only to refused addresses, or nothing answered.</exception>
    public static async Task<Stream> ConnectAsync(
        DnsEndPoint endpoint,
        string scheme,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve,
        CancellationToken ct
    )
    {
        if (scheme != Uri.UriSchemeHttps)
            throw new HomeAssistantException(
                HomeAssistantFailure.Refused,
                $"Sailfold connects to Home Assistant only over https, so nothing was sent to '{endpoint.Host}' over {scheme}. {HowToServeHttps}"
            );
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
        var allowed = addresses.Where(IsAllowed).ToArray();
        if (allowed.Length == 0)
            throw new HomeAssistantException(
                HomeAssistantFailure.Refused,
                $"'{endpoint.Host}' did not resolve to an address Sailfold may contact, so nothing was sent. Check what the name resolves to on the Sailfold PC and approve an address of the hub itself."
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
