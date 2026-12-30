using Sailfold.Gateway;

namespace Sailfold.Tests;

/// <summary>Each setting the Gateway refuses to start with, and that the refusal happens when the real Gateway starts.</summary>
public sealed class GatewayStartupTests
{
    private const string Member = "https://idp.test/|alex";

    private static GatewayOptions Valid() =>
        new()
        {
            PublicUrl = "https://gateway.example.test",
            Authority = "https://idp.test/",
            Users = [new() { Subject = Member, Name = "Alex", Access = "write" }],
        };

    private static GatewayAdminOptions Admin(
        string? listen = "http://127.0.0.1:5181",
        string? address = "https://gateway.example.test:8443",
        params string[] users
    ) => new() { ListenUrl = listen, PublicUrl = address, Users = [.. users] };

    private static readonly Dictionary<string, (bool Development, Action<GatewayOptions> Change, string Named)> Refusals = new()
    {
        ["no listen address"] = (false, o => o.ListenUrl = "", "must be loopback"),
        ["every interface"] = (false, o => o.ListenUrl = "http://0.0.0.0:5180", "must be loopback"),
        ["every IPv6 interface"] = (false, o => o.ListenUrl = "http://[::]:5180", "must be loopback"),
        ["wildcard host"] = (false, o => o.ListenUrl = "http://*:5180", "must be loopback"),
        ["network address"] = (true, o => o.ListenUrl = "http://192.0.2.10:5180", "must be loopback"),
        ["one of two addresses public"] = (false, o => o.ListenUrl = "http://127.0.0.1:5180;http://192.0.2.10:5180", "must be loopback"),
        ["HTTPS listener"] = (false, o => o.ListenUrl = "https://127.0.0.1:5180", "must be loopback"),
        ["HTTP public address"] = (false, o => o.PublicUrl = "http://gateway.example.test", "Gateway:PublicUrl"),
        ["relative public address"] = (false, o => o.PublicUrl = "gateway.example.test", "Gateway:PublicUrl"),
        ["development key in Production"] = (false, o => o.DevSigningKey = new string('k', 32), "Gateway:DevSigningKey is only allowed"),
        ["short development key"] = (true, o => o.DevSigningKey = new string('k', 31), "at least 32 characters"),
        ["no authority"] = (false, o => o.Authority = " ", "Gateway:Authority"),
        ["web client secret in Production"] = (false, o => o.Web.ClientSecret = "synthetic", "Gateway:Web:ClientSecret is only allowed"),
        ["idle minutes too low"] = (false, o => o.Web.IdleMinutes = 0, "Gateway:Web:IdleMinutes"),
        ["idle minutes too high"] = (false, o => o.Web.IdleMinutes = 1441, "Gateway:Web:IdleMinutes"),
        ["absolute hours too low"] = (false, o => o.Web.AbsoluteHours = 0, "Gateway:Web:AbsoluteHours"),
        ["absolute hours too high"] = (false, o => o.Web.AbsoluteHours = 25, "Gateway:Web:AbsoluteHours"),
        ["web client also mobile"] = (false, o => { o.Web.ClientId = "client"; o.MobileClientIds = ["client"]; }, "Gateway:MobileClientIds"),
        ["no users"] = (false, o => o.Users = [], "Gateway:Users is empty"),
        ["unknown access level"] = (false, o => o.Users[0].Access = "admin", "Access must be"),
        ["admin users without listener"] = (false, o => o.Admin = Admin(null, null, Member), "no ListenUrl"),
        ["admin address without listener"] = (false, o => o.Admin = Admin(null), "no ListenUrl"),
        ["admin listener on the network"] = (false, o => o.Admin = Admin("http://192.0.2.10:5181", users: Member), "Gateway:Admin:ListenUrl"),
        ["admin HTTPS listener"] = (false, o => o.Admin = Admin("https://127.0.0.1:5181", users: Member), "Gateway:Admin:ListenUrl"),
        ["admin listener without a port"] = (false, o => o.Admin = Admin("http://127.0.0.1:0", users: Member), "Gateway:Admin:ListenUrl"),
        ["admin port shared"] = (false, o => o.Admin = Admin("http://127.0.0.1:5180", users: Member), "port 5180"),
        ["admin without public address"] = (false, o => o.Admin = Admin(address: null, users: Member), "Gateway:Admin:PublicUrl"),
        ["admin HTTP public address"] = (false, o => o.Admin = Admin(address: "http://gateway.example.test:8443", users: Member), "Gateway:Admin:PublicUrl"),
        ["admin on another host"] = (false, o => o.Admin = Admin(address: "https://other.example.test:8443", users: Member), "Gateway:Admin:PublicUrl"),
        ["admin on the public port"] = (false, o => o.Admin = Admin(address: "https://gateway.example.test", users: Member), "Gateway:Admin:PublicUrl"),
        ["admin without users"] = (false, o => o.Admin = Admin(), "Gateway:Admin:Users is empty"),
        ["admin who is not a member"] = (false, o => o.Admin = Admin(users: "https://idp.test/|stranger"), "Gateway:Admin:Users has"),
        ["host administrator who is not a member"] = (false, o => o.HostWatch.Administrators = ["https://idp.test/|stranger"], "Gateway:HostWatch:Administrators"),
    };

    /// <summary>The names of the refused settings.</summary>
    public static TheoryData<string> RefusalNames => new(Refusals.Keys);

    /// <summary>One wrong setting in an otherwise valid configuration is refused, and the message names it.</summary>
    /// <param name="name">The case in the refusal table.</param>
    [Theory]
    [MemberData(nameof(RefusalNames))]
    public void An_unsafe_or_incomplete_setting_is_refused(string name)
    {
        var (development, change, named) = Refusals[name];
        Valid().Validate(development);
        var options = Valid();
        change(options);

        var error = Assert.Throws<InvalidOperationException>(() => options.Validate(development));

        Assert.Contains(named, error.Message);
    }

    /// <summary>Bound addresses other than plain HTTP loopback, and an HTTP public address in Production, are refused.</summary>
    /// <param name="bound">The listener addresses, separated by semicolons.</param>
    /// <param name="publicUrl">The configured public address.</param>
    /// <param name="named">Text the message has to contain.</param>
    [Theory]
    [InlineData("", "https://gateway.example.test", "non-loopback")]
    [InlineData("http://0.0.0.0:5180", "https://gateway.example.test", "non-loopback")]
    [InlineData("http://[::]:5180", "https://gateway.example.test", "non-loopback")]
    [InlineData("http://127.0.0.1:5180;http://192.0.2.10:5180", "https://gateway.example.test", "non-loopback")]
    [InlineData("https://127.0.0.1:5180", "https://gateway.example.test", "non-loopback")]
    [InlineData("http://127.0.0.1:5180", "http://gateway.example.test", "Gateway:PublicUrl")]
    [InlineData("http://127.0.0.1:5180", "not a url", "Gateway:PublicUrl")]
    public void An_unsafe_bound_address_is_refused(string bound, string publicUrl, string named)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            GatewayOptions.ValidateBoundAddresses(
                bound.Split(';', StringSplitOptions.RemoveEmptyEntries),
                publicUrl,
                isDevelopment: false
            )
        );

        Assert.Contains(named, error.Message);
    }

    /// <summary>Loopback listeners behind an HTTPS public address are accepted.</summary>
    [Fact]
    public void Loopback_listeners_are_accepted() =>
        GatewayOptions.ValidateBoundAddresses(
            ["http://127.0.0.1:5180", "http://[::1]:5181"],
            "https://gateway.example.test",
            isDevelopment: false
        );

    /// <summary>The Gateway process itself stops, naming the setting, rather than serving with it.</summary>
    [Fact]
    public async Task The_Gateway_does_not_start_with_a_development_key_in_Production()
    {
        var folder = Directory.CreateTempSubdirectory("sf-gateway-").FullName;
        try
        {
            using var gateway = GatewayRouteTests.Launch(
                folder,
                new Dictionary<string, object>
                {
                    ["Gateway"] = new
                    {
                        ListenUrl = $"http://127.0.0.1:{AdminExplorerGateTests.FreePort()}",
                        PublicUrl = "https://gateway.example.test",
                        DevSigningKey = new string('k', 32),
                        Users = new[] { new { Subject = Member, Name = "Alex", Access = "read" } },
                    },
                    ["Sailfold:Logging:FilePath"] = Path.Combine(folder, "gateway.log"),
                },
                "Production",
                out var log
            );
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            try
            {
                await gateway.WaitForExitAsync(limit.Token);
            }
            finally
            {
                if (!gateway.HasExited)
                    gateway.Kill(entireProcessTree: true);
                await gateway.WaitForExitAsync();
            }
            // Flushes the redirected output.
            gateway.WaitForExit();

            Assert.NotEqual(0, gateway.ExitCode);
            Assert.Contains("Gateway:DevSigningKey is only allowed", log.ToString());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
