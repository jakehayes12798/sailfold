using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sailfold.Tests;

/// <summary>
/// The real Gateway, started as its own process with the web app built in: the routes Program.cs maps keep their own
/// answers. Its database address is one nothing listens on and every setting is synthetic, so it reaches no live service.
/// </summary>
public sealed partial class GatewayRouteTests
{
    private const string AppMarker = "synthetic-app";

    /// <summary>A request to one mapped route and the answer that route, not the app, gives to a signed-out caller.</summary>
    private sealed record Probe(string Method, string Route, HttpStatusCode Status, string? Shows = null, string? Path = null);

    private static readonly Probe[] Probes =
    [
        new("GET", "/healthz", HttpStatusCode.OK, """{"status":"ok"}"""),
        new("POST", "/mcp", HttpStatusCode.Unauthorized),
        new("GET", "/.well-known/oauth-protected-resource/mcp", HttpStatusCode.OK, "authorization_servers"),
        new("POST", "/health/connect/import", HttpStatusCode.Unauthorized),
        new("POST", "/wellness/usage/import", HttpStatusCode.Unauthorized),
        new("POST", "/mobile/recordings/preview", HttpStatusCode.Unauthorized),
        new("GET", "/mobile/recordings/capabilities", HttpStatusCode.Unauthorized),
        new("POST", "/mobile/recordings/{draftId:guid}/confirm", HttpStatusCode.Unauthorized),
        new("DELETE", "/mobile/recordings/{draftId:guid}", HttpStatusCode.Unauthorized),
        new("GET", "/mobile/recordings/{recordingId:guid}/audio", HttpStatusCode.Unauthorized),
        new("GET", "/web/recordings/{recordingId:guid}/audio", HttpStatusCode.Unauthorized),
        new("POST", "/attachments", HttpStatusCode.Unauthorized),
        new("POST", "/attachments/videos", HttpStatusCode.Unauthorized),
        new("GET", "/attachments/{attachmentId:guid}/content", HttpStatusCode.Unauthorized),
        // The viewer page is public and holds nothing about the photo.
        new("GET", "/attachments/{attachmentId:guid}/view", HttpStatusCode.OK, "<img"),
        new("GET", "/attachments/{attachmentId:guid}/watch", HttpStatusCode.OK, "<video"),
        new("GET", "/health-systems/callback", HttpStatusCode.Redirect),
        new("GET", "/health-systems/connect", HttpStatusCode.BadRequest, "expired or was already used"),
        new("POST", "/health-systems/connect", HttpStatusCode.BadRequest, "expired or was already used"),
        new("GET", "/privacy", HttpStatusCode.OK, "Google"),
        new("GET", "/google/connect", HttpStatusCode.BadRequest, "expired or was already used"),
        new("POST", "/google/connect", HttpStatusCode.BadRequest, "expired or was already used"),
        new("GET", "/google/callback", HttpStatusCode.BadRequest),
        new("GET", "/plaid/link", HttpStatusCode.BadRequest, "expired or was already used"),
        new("POST", "/plaid/link", HttpStatusCode.BadRequest, "expired or was already used"),
        new("POST", "/plaid/callback", HttpStatusCode.BadRequest, "message"),
        new("POST", "/plaid/webhook", HttpStatusCode.Unauthorized),
        new("GET", "/finance/credit-report/import", HttpStatusCode.OK, "<form"),
        new("POST", "/finance/credit-report/recipient", HttpStatusCode.BadRequest, "message"),
        new("POST", "/finance/credit-report/preview", HttpStatusCode.BadRequest, "Report not imported"),
        new("POST", "/finance/credit-report/confirm", HttpStatusCode.BadRequest, "Report not saved"),
        new("GET", "/smarthome/connect", HttpStatusCode.BadRequest, "expired or was already used"),
        new("POST", "/smarthome/connect", HttpStatusCode.BadRequest),
        new("GET", "/smarthome/confirm", HttpStatusCode.BadRequest, "expired, was already used"),
        new("POST", "/smarthome/confirm", HttpStatusCode.BadRequest),
        // With no pet care owner configured, both refuse in their own words.
        new("GET", "/pet-care", HttpStatusCode.NotFound, "pet care link is unavailable"),
        new("POST", "/pet-care/read", HttpStatusCode.NotFound, "pet care link is unavailable"),
        new("GET", "/web/session", HttpStatusCode.OK, "\"signedIn\":false"),
        new("GET", "/web/signin", HttpStatusCode.ServiceUnavailable, "Gateway:Web:ClientId"),
        new("GET", "/web/signin-callback", HttpStatusCode.ServiceUnavailable, "Gateway:Web:ClientId"),
        new("POST", "/web/signout", HttpStatusCode.ServiceUnavailable, "Gateway:Web:ClientId"),
        // Browser notification enrollment answers only a web session.
        new("GET", "/web/push", HttpStatusCode.Unauthorized),
        new("POST", "/web/push/subscription", HttpStatusCode.Unauthorized),
        new("POST", "/web/push/remove", HttpStatusCode.Unauthorized),
        // Chat answers only a web session.
        new("GET", "/web/chat", HttpStatusCode.Unauthorized),
        new("POST", "/web/chat", HttpStatusCode.Unauthorized),
        new("GET", "/favicon.svg", HttpStatusCode.OK, "<svg"),
        new("GET", "/favicon.ico", HttpStatusCode.OK),
        new("GET", "/lockup.svg", HttpStatusCode.OK, "<svg"),
        new("GET", "/lockup-dark.svg", HttpStatusCode.OK, "<svg"),
        new("GET", "/apple-touch-icon.png", HttpStatusCode.OK),
        new("GET", "/icon-512.png", HttpStatusCode.OK),
    ];

    [GeneratedRegex(@"\bMap(?:Get|Post|Put|Patch|Delete|Methods|Mcp)\(\s*""(/[^""]*)""")]
    private static partial Regex LiteralRoute();

    /// <summary>A route added to the Gateway has to be listed here. The explorer's and the app's own routes are tested elsewhere.</summary>
    [Fact]
    public void Every_route_the_Gateway_maps_is_probed()
    {
        var mapped = Directory
            .GetFiles(Path.Combine(TestRepository.Root(), "Sailfold.Gateway"), "*.cs")
            .Where(file => Path.GetFileName(file) != "WebHosting.cs")
            .SelectMany(file => LiteralRoute().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
            .ToList();

        Assert.Contains("/plaid/webhook", mapped);
        Assert.All(mapped, route =>
            Assert.Contains(Probes, probe => probe.Route == route || probe.Route == "/mobile/recordings" + route)
        );
    }

    /// <summary>With the web app served, each route answers as itself: its own status and body, never the app's page.</summary>
    [Fact]
    public async Task With_the_app_served_every_mapped_route_keeps_its_own_answer()
    {
        var folder = Directory.CreateTempSubdirectory("ge-gateway-").FullName;
        try
        {
            using var gateway = Start(folder, out var client, out var log);
            using (client)
            {
                try
                {
                    await Ready(gateway, client, log);
                    var page = await client.GetAsync("/dashboard");
                    Assert.Contains(AppMarker, await page.Content.ReadAsStringAsync());

                    var wrong = new List<string>();
                    foreach (var probe in Probes)
                    {
                        var path = probe.Path ?? GuidSegment().Replace(probe.Route, Guid.NewGuid().ToString());
                        var request = new HttpRequestMessage(new HttpMethod(probe.Method), path);
                        if (probe.Method == "POST")
                            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                        var response = await client.SendAsync(request);
                        var body = await response.Content.ReadAsStringAsync();
                        if (response.StatusCode != probe.Status || body.Contains(AppMarker, StringComparison.Ordinal)
                            || probe.Shows is not null && !body.Contains(probe.Shows, StringComparison.Ordinal))
                            wrong.Add($"{probe.Method} {probe.Route}: {(int)response.StatusCode}, expected {(int)probe.Status}: {body[..Math.Min(body.Length, 200)]}");
                    }
                    Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
                }
                finally
                {
                    gateway.Kill(entireProcessTree: true);
                    await gateway.WaitForExitAsync();
                }
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [GeneratedRegex(@"\{\w+:guid\}")]
    private static partial Regex GuidSegment();

    private static Process Start(string folder, out HttpClient client, out StringBuilder log)
    {
        var app = Directory.CreateDirectory(Path.Combine(folder, "webapp")).FullName;
        File.WriteAllText(Path.Combine(app, "index.html"), $"<!doctype html><title>{AppMarker}</title>");
        var address = $"http://127.0.0.1:{AdminExplorerGateTests.FreePort()}";
        client = Client(address);
        return Launch(
            folder,
            new Dictionary<string, object>
                {
                    ["Gateway"] = new
                    {
                        ListenUrl = address,
                        PublicUrl = address,
                        DevSigningKey = "synthetic-signing-key-for-route-tests-only",
                        Users = new[] { new { Subject = "https://idp.test/|alex", Name = "Alex", Access = "read" } },
                        Web = new { StaticRoot = app },
                    },
                    // Nothing listens on port 1, so no route and no background worker can reach a database.
                    ["Sailfold:Database:ConnectionString"] = "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=1",
                    ["Sailfold:Documents:Root"] = Path.Combine(folder, "documents"),
                    ["Sailfold:Logging:FilePath"] = Path.Combine(folder, "gateway.log"),
                    ["Sailfold:SmartHome:AllowedOrigins:0"] = "https://homeassistant.test:8123",
                    ["Sailfold:SmartHome:Owner"] = "https://idp.test/|alex",
                    ["Sailfold:SmartHome:TokenProjectId"] = "synthetic-project",
                },
            "Development",
            out log
        );
    }

    /// <summary>A client for one Gateway address that hands redirects back to the test.</summary>
    /// <param name="address">The address the Gateway listens on.</param>
    /// <returns>The client, which the caller disposes.</returns>
    internal static HttpClient Client(string address) =>
        new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };

    /// <summary>Starts the built Gateway as its own process, reading only the given settings and variables.</summary>
    /// <param name="folder">An empty folder for the settings file, used as the working directory and user profile.</param>
    /// <param name="values">The settings, written to the file named by SAILFOLD_GATEWAY_CONFIG.</param>
    /// <param name="environment">The ASPNETCORE_ENVIRONMENT value.</param>
    /// <param name="log">The process output, filled as it arrives. Lock it before reading while the process runs.</param>
    /// <param name="variables">Further environment variables for the process.</param>
    /// <returns>The started process, which the caller stops and disposes.</returns>
    internal static Process Launch(
        string folder,
        Dictionary<string, object> values,
        string environment,
        out StringBuilder log,
        params (string Name, string Value)[] variables
    )
    {
        var settings = Path.Combine(folder, "gateway.json");
        File.WriteAllText(settings, JsonSerializer.Serialize(values));

        var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "Sailfold.Gateway.dll")])
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var name in start.Environment.Keys.ToList())
            if (name.StartsWith("Sailfold", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Gateway", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Authentication", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("BWS_", StringComparison.OrdinalIgnoreCase))
                start.Environment.Remove(name);
        // Points User Secrets at the empty folder, so a developer's real settings are not read.
        start.Environment["APPDATA"] = folder;
        start.Environment["HOME"] = folder;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = environment;
        start.Environment["SAILFOLD_GATEWAY_CONFIG"] = settings;
        foreach (var (name, value) in variables)
            start.Environment[name] = value;

        var output = log = new StringBuilder();
        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, line) => { lock (output) output.AppendLine(line.Data); };
        process.ErrorDataReceived += (_, line) => { lock (output) output.AppendLine(line.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    /// <summary>Waits until the Gateway answers /healthz, or fails with its output.</summary>
    /// <param name="gateway">The started process.</param>
    /// <param name="client">A client for its address.</param>
    /// <param name="log">The output collected so far.</param>
    /// <returns>A task that completes when the Gateway is ready.</returns>
    internal static async Task Ready(Process gateway, HttpClient client, StringBuilder log)
    {
        for (var deadline = DateTime.UtcNow.AddMinutes(1); DateTime.UtcNow < deadline && !gateway.HasExited; await Task.Delay(200))
        {
            try
            {
                if ((await client.GetAsync("/healthz")).IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }
        }
        string said;
        lock (log)
            said = log.ToString();
        Assert.Fail($"The Gateway did not answer /healthz within a minute. Its output follows; fix the setting or startup error it names.{Environment.NewLine}{said}");
    }
}
