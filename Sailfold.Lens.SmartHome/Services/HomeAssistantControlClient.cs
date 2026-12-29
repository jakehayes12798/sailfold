using System.Net;
using System.Net.Security;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace Sailfold.Lens.SmartHome.Services;

/// <summary>A change the hub did not confirm.</summary>
/// <param name="mayHaveChanged">Whether the device may have changed anyway, so nothing may claim that it did not.</param>
/// <param name="message">What failed, why and what to do next. Holds no token and no response body.</param>
/// <param name="inner">The underlying error, for the log.</param>
public sealed class HomeAssistantControlException(
    bool mayHaveChanged,
    string message,
    Exception? inner = null
) : Exception(message, inner)
{
    /// <summary>Whether the device may have changed anyway.</summary>
    public bool MayHaveChanged { get; } = mayHaveChanged;
}

/// <summary>
/// The only code that can change anything on Home Assistant (ADR-0023), kept apart from the
/// <see cref="HomeAssistantClient">read client</see> so that reading never gains the ability to write. Its handler sends nothing
/// but <c>turn_on</c> and <c>turn_off</c> for a light or a switch. Whether a particular device may be changed is decided by
/// <see cref="SmartHomeControl">SmartHomeControl</see>.
/// </summary>
public sealed partial class HomeAssistantControlClient : IDisposable
{
    private readonly HttpClient _http;

    /// <summary>Creates the client.</summary>
    /// <param name="resolve">Overrides name resolution, for tests.</param>
    public HomeAssistantControlClient(Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
        : this(resolve, null) { }

    /// <summary>Creates a client that validates certificates its own way, for tests.</summary>
    /// <param name="resolve">Overrides name resolution.</param>
    /// <param name="certificateCheck">Overrides certificate validation; null keeps the system's.</param>
    internal HomeAssistantControlClient(
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve,
        RemoteCertificateValidationCallback? certificateCheck
    )
    {
        _http = new HttpClient(new SwitchOnlyHandler { InnerHandler = HomeAssistantAddress.CreateHandler(resolve, certificateCheck) })
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = HomeAssistantClient.MaxResponseBytes,
        };
    }

    /// <summary>Turns one light or switch on or off. It is sent once and never retried.</summary>
    /// <param name="origin">The approved origin.</param>
    /// <param name="token">The access token.</param>
    /// <param name="entityId">A <c>light.</c> or <c>switch.</c> entity id.</param>
    /// <param name="on">True to turn it on.</param>
    /// <returns>A task that completes when the hub accepted the request.</returns>
    /// <exception cref="HomeAssistantControlException">The hub did not confirm the change.</exception>
    public async Task SwitchAsync(string origin, string token, string entityId, bool on)
    {
        if (!HomeAssistantClient.IsEntityId(entityId))
            throw new HomeAssistantControlException(false, "That is not a Home Assistant entity id, so nothing was sent.");
        var domain = entityId.Split('.')[0];
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{origin}/api/services/{domain}/{(on ? "turn_on" : "turn_off")}"
        )
        {
            Content = JsonContent.Create(new { entity_id = entityId }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await _http.SendAsync(request);
            if (response.IsSuccessStatusCode)
                return;
            var status = (int)response.StatusCode;
            // These answers mean the hub did not run the request. Anything else leaves it unknown.
            var rejected = status is (>= 300 and < 400) or 400 or 401 or 403 or 404 or 405;
            throw new HomeAssistantControlException(
                !rejected,
                status is 401 or 403
                    ? $"Home Assistant rejected the access token or did not permit the change (HTTP {status}). Check the token's user in Home Assistant, or connect again with start_home_assistant_connection."
                    : $"Home Assistant answered HTTP {status}. Check the hub's own log."
            );
        }
        catch (HttpRequestException ex)
        {
            // The address check's own refusal arrives wrapped, before anything was sent.
            if (ex.InnerException is HomeAssistantException refused)
                throw new HomeAssistantControlException(false, refused.Message, ex);
            var notSent = ex.HttpRequestError
                is HttpRequestError.NameResolutionError
                    or HttpRequestError.ConnectionError
                    or HttpRequestError.SecureConnectionError;
            throw new HomeAssistantControlException(
                !notSent,
                $"Home Assistant could not be reached ({ex.HttpRequestError}). Check that the hub is running.",
                ex
            );
        }
        catch (OperationCanceledException ex)
        {
            throw new HomeAssistantControlException(true, "Home Assistant did not reply in time. Check that the hub is running.", ex);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    /// <summary>Rejects every request that is not turning a light or a switch on or off, whatever code built it.</summary>
    internal sealed partial class SwitchOnlyHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (
                request.Method != HttpMethod.Post
                || !SwitchPath().IsMatch(request.RequestUri?.AbsolutePath ?? "")
            )
                throw new HomeAssistantControlException(
                    false,
                    "Sailfold only turns lights and plugs on or off, so this request was not sent."
                );
            return base.SendAsync(request, cancellationToken);
        }

        [GeneratedRegex(@"^/api/services/(light|switch)/(turn_on|turn_off)\z")]
        private static partial Regex SwitchPath();
    }
}
