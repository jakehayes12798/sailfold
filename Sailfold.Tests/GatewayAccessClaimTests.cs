using System.Security.Claims;
using Sailfold.Gateway;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Sailfold.Tests;

/// <summary>Access is decided only by the allow-list: a token that already carries an access claim gets no credit for it.</summary>
public class GatewayAccessClaimTests
{
    /// <summary>Only the category and a server-generated reference may leave the diagnostic boundary.</summary>
    [Theory]
    [InlineData("'private' is not a valid yyyy-MM-dd date.", "invalid-date")]
    [InlineData("Not permitted: private", "access")]
    [InlineData("private", "tool-failure")]
    [InlineData("Invalid argument: private", "input")]
    public void Mobile_tool_diagnostics_are_bounded(string raw, string expected)
    {
        var failure = MobileToolError.Redact([raw]);
        Assert.Equal(expected, failure.Category);
        Assert.True(Guid.TryParseExact(failure.Reference, "N", out _));
        Assert.DoesNotContain("private", failure.ToString());
    }

    private const string Issuer = "https://issuer.example/";
    private const string Allowed = Issuer + "|user-1";

    private static HouseholdAccessClaims Transformer(
        string access = "read",
        bool enforceConnectorScopes = false
    ) =>
        new(
            new GatewayOptions
            {
                EnforceConnectorScopes = enforceConnectorScopes,
                MobileClientIds = ["mobile"],
                Users =
                [
                    new GatewayUser
                    {
                        Subject = Allowed,
                        Name = "Allowed",
                        Access = access,
                    },
                ],
            }
        );

    private static ClaimsPrincipal Principal(string sub, params Claim[] extra)
    {
        var identity = new ClaimsIdentity(
            [new Claim("iss", Issuer), new Claim("sub", sub), .. extra],
            "test"
        );
        return new ClaimsPrincipal(identity);
    }

    private static string[] AccessClaims(ClaimsPrincipal p) =>
        p.Claims.Where(c => c.Type == GatewayPolicy.AccessClaim).Select(c => c.Value).ToArray();

    [Fact]
    public async Task A_forged_access_claim_is_removed_for_a_person_not_on_the_allow_list()
    {
        var forged = Principal("someone-else", new Claim(GatewayPolicy.AccessClaim, "write"));

        var result = await Transformer().TransformAsync(forged);

        Assert.Empty(AccessClaims(result));
    }

    [Fact]
    public async Task A_forged_access_claim_never_raises_an_allow_listed_persons_access()
    {
        var forged = Principal("user-1", new Claim(GatewayPolicy.AccessClaim, "write"));

        var result = await Transformer("read").TransformAsync(forged);

        Assert.Equal(["read"], AccessClaims(result));
    }

    [Fact]
    public async Task An_allow_listed_person_gets_the_access_the_allow_list_gives()
    {
        var result = await Transformer("write").TransformAsync(Principal("user-1"));

        Assert.Equal(["write"], AccessClaims(result));
    }

    [Fact]
    public async Task Transforming_twice_does_not_duplicate_or_keep_a_stale_claim()
    {
        var transformer = Transformer("read");

        var once = await transformer.TransformAsync(Principal("user-1"));
        var twice = await transformer.TransformAsync(once);

        Assert.Equal(["read"], AccessClaims(twice));
    }

    [Fact]
    public async Task An_unauthenticated_caller_is_left_untouched()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        var result = await Transformer().TransformAsync(anonymous);

        Assert.Same(anonymous, result);
    }

    /// <summary>A native token must carry the corresponding API scope and cannot exceed local access.</summary>
    [Theory]
    [InlineData("write", "openid", null)]
    [InlineData("write", "guardianeye:write", null)]
    [InlineData("write", "guardianeye:read", "read")]
    [InlineData("read", "guardianeye:read guardianeye:write", "read")]
    [InlineData("write", "guardianeye:read guardianeye:write", "write")]
    public async Task Native_tokens_require_matching_scopes(
        string access,
        string scopes,
        string? expected
    )
    {
        foreach (var enforce in new[] { false, true })
        foreach (var name in new[] { "azp", "client_id" })
        {
            var principal = Principal(
                "user-1",
                new Claim(name, "mobile"),
                new Claim("scope", scopes)
            );
            var transformed = await Transformer(access, enforce).TransformAsync(principal);
            Assert.Equal(expected, GatewayPolicy.AccessOf(transformed));
        }
    }

    /// <summary>Enforcement is off unless configured, so a connector without scopes keeps the allow-list access.</summary>
    [Theory]
    [InlineData("write", null)]
    [InlineData("write", "openid")]
    [InlineData("read", null)]
    public async Task Connector_scopes_are_not_required_by_default(string access, string? scopes)
    {
        var options = new GatewayOptions
        {
            Users = [new GatewayUser { Subject = Allowed, Access = access }],
        };
        Assert.False(options.EnforceConnectorScopes);

        var result = await new HouseholdAccessClaims(options).TransformAsync(Connector(scopes));

        Assert.Equal(access, GatewayPolicy.AccessOf(result));
    }

    /// <summary>With enforcement on, a connector gets the lower of its allow-list access and its token scopes.</summary>
    [Theory]
    [InlineData("write", null, null)]
    [InlineData("write", "openid", null)]
    [InlineData("write", "guardianeye:write", null)]
    [InlineData("write", "guardianeye:read", "read")]
    [InlineData("write", "openid guardianeye:read guardianeye:write", "write")]
    [InlineData("read", "guardianeye:read", "read")]
    [InlineData("read", "guardianeye:read guardianeye:write", "read")]
    public async Task Enforced_connector_scopes_cap_the_allow_list_access(
        string access,
        string? scopes,
        string? expected
    )
    {
        var result = await Transformer(access, true).TransformAsync(Connector(scopes));

        Assert.Equal(expected, GatewayPolicy.AccessOf(result));
    }

    /// <summary>A read-only token cannot call a write tool, and is told which scope is missing.</summary>
    [Fact]
    public async Task A_read_only_token_cannot_call_a_write_tool_for_a_write_member()
    {
        var transformer = Transformer("write", true);
        var caller = await transformer.TransformAsync(
            await transformer.TransformAsync(Connector("guardianeye:read"))
        );
        var access = GatewayPolicy.AccessOf(caller);

        Assert.True(GatewayPolicy.Allows(access, "list_pets"));
        Assert.False(GatewayPolicy.Allows(access, "add_pet"));
        Assert.Single(caller.FindAll(GatewayPolicy.MissingScopeClaim));
        var message = GatewayPolicy.DeniedMessage(caller, "add_pet");
        Assert.Contains("add_pet", message);
        Assert.Contains("guardianeye:write", message);
        Assert.Contains("reconnect", message);
        Assert.DoesNotContain("scope", GatewayPolicy.DeniedMessage(caller, "import_document"));
    }

    /// <summary>A read-level member is refused by the allow-list, so granting a scope would not help and is not suggested.</summary>
    [Fact]
    public async Task A_read_member_is_not_told_to_get_a_scope()
    {
        var caller = await Transformer("read", true).TransformAsync(Connector("guardianeye:read"));

        Assert.DoesNotContain("scope", GatewayPolicy.DeniedMessage(caller, "add_pet"));
    }

    [Fact]
    public async Task A_forged_missing_scope_claim_is_removed()
    {
        var result = await Transformer("write")
            .TransformAsync(
                Principal(
                    "user-1",
                    new Claim(GatewayPolicy.MissingScopeClaim, GatewayPolicy.WriteScope)
                )
            );

        Assert.Empty(result.FindAll(GatewayPolicy.MissingScopeClaim));
    }

    /// <summary>The setting binds from configuration text, which is how the installed service supplies it.</summary>
    [Fact]
    public void Connector_scope_enforcement_binds_from_configuration()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?> { ["Gateway:EnforceConnectorScopes"] = "true" }
            )
            .Build();

        Assert.True(GatewayOptions.From(config).EnforceConnectorScopes);
    }

    /// <summary>Local test tokens keep working when enforcement is tried out in development.</summary>
    [Fact]
    public void Dev_tokens_carry_both_scopes()
    {
        var token = DevTokens.Mint(
            new GatewayOptions { DevSigningKey = new string('k', 32) },
            "dev-writer"
        );

        var scope = new JsonWebToken(token).GetClaim("scope").Value;

        Assert.Equal("guardianeye:read guardianeye:write", scope);
    }

    private static ClaimsPrincipal Connector(string? scopes) =>
        scopes is null
            ? Principal("user-1", new Claim("azp", "connector"))
            : Principal("user-1", new Claim("azp", "connector"), new Claim("scope", scopes));
}
