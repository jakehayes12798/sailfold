using System.ComponentModel;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Sailfold.Core.Tools;
using Sailfold.Data;

namespace Sailfold.Gateway;

/// <summary>Member-owned location controls and authorized location reads.</summary>
/// <param name="factory">The core database factory.</param>
/// <param name="http">The current signed-in request.</param>
/// <param name="clock">The server clock for observation freshness.</param>
/// <param name="configuration">The location collection policy settings.</param>
[McpServerToolType]
public sealed class HouseholdLocationTools(
    IDbContextFactory<CoreDbContext> factory, IHttpContextAccessor http, TimeProvider clock,
    IConfiguration? configuration = null)
{
    internal const string ReadTool = "get_household_location";
    internal const string ModeTool = "set_location_sharing_mode";
    internal const string GrantTool = "grant_location_access";
    internal const string RevokeTool = "revoke_location_access";
    internal const string ProximityTool = "get_location_proximity";

    /// <summary>Shows the signed-in member's controls, authorized observations and available saved places.</summary>
    [McpServerTool(Name = ReadTool, ReadOnly = true)]
    [Description("Read Household Location and authorized saved places. Location marks describe recent or stale observations.")]
    public Task<string> Read(CancellationToken ct) => ToolErrors.RunAsync(ReadTool, () =>
        RunAsync(ReadTool, appOnly: false, (service, caller) => service.ReadAsync(caller, ct), ct));

    /// <summary>Changes only the signed-in owner's collection and sharing mode.</summary>
    [McpServerTool(Name = ModeTool)]
    [Description("Set your location sharing mode after reviewing the effect in a signed-in Sailfold app.")]
    public Task<string> SetMode(string mode, CancellationToken ct, Guid? expectedRevision = null) =>
        ToolErrors.RunAsync(ModeTool, () => RunAsync(ModeTool, appOnly: true, (service, caller) =>
        {
            if (mode is HouseholdLocationService.Foreground or HouseholdLocationService.Background
                && MemberSession.From(http.HttpContext) is not MobileSession)
                throw new UnauthorizedAccessException("Starting location collection needs a registered phone. Open Household Location on the phone.");
            return service.SetModeAsync(caller, mode, expectedRevision, ct);
        }, ct));

    /// <summary>Grants a named household member exactly one purpose.</summary>
    [McpServerTool(Name = GrantTool)]
    [Description("Allow a household member to view your location on the map, or use a proximity result for one purpose and owned saved place.")]
    public Task<string> Grant(Guid member, string purpose, CancellationToken ct, Guid? placeId = null) =>
        ToolErrors.RunAsync(GrantTool, () => RunAsync(GrantTool, appOnly: true, async (service, caller) =>
            new { grantId = await service.GrantAsync(caller, member, purpose, placeId, ct) }, ct));

    /// <summary>Stops a grant created by the signed-in location owner.</summary>
    [McpServerTool(Name = RevokeTool, Destructive = true)]
    [Description("Revoke your location grant for the selected member and purpose.")]
    public Task<string> Revoke(Guid grantId, CancellationToken ct) =>
        ToolErrors.RunAsync(RevokeTool, () => RunAsync(RevokeTool, appOnly: true, async (service, caller) =>
        {
            await service.RevokeAsync(caller, grantId, ct);
            return new { revoked = grantId };
        }, ct));

    /// <summary>Returns a bounded proximity result for a named purpose, without coordinates.</summary>
    [McpServerTool(Name = ProximityTool, ReadOnly = true)]
    [Description("Check proximity to the saved place authorized by a Pulse, Weather or Automation grant. Returns a result with freshness and accuracy.")]
    public Task<string> Proximity(Guid grantId, string purpose, CancellationToken ct) =>
        ToolErrors.RunAsync(ProximityTool, () => RunAsync(ProximityTool, appOnly: false,
            (service, caller) => service.ProximityAsync(caller, grantId, purpose, ct), ct));

    private async Task<string> RunAsync<T>(string tool, bool appOnly,
        Func<HouseholdLocationService, HouseholdCaller, Task<T>> action, CancellationToken ct)
    {
        var context = http.HttpContext;
        if (context is not null)
            context.Response.Headers.CacheControl = "no-store";
        var session = appOnly ? MemberSession.Require(context) : null;
        await using var db = await factory.CreateDbContextAsync(ct);
        var caller = await HouseholdAccess.ResolveMemberAsync(db, "Household Location", ct);
        if (session is not null && session.PersonId != caller.PersonId)
            throw new UnauthorizedAccessException("The location session does not match this person. Sign in again before changing sharing.");
        var policy = tool == ReadTool ? LocationCollectionPolicy.From(configuration) : null;
        var result = await action(new HouseholdLocationService(db, clock, policy), caller);
        return JsonSerializer.Serialize(result, ToolJson.Options);
    }
}
