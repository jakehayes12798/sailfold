using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

/// <summary>Enrolls the signed-in phone for push notifications and reports whether permission needs recovery.</summary>
[McpServerToolType]
public sealed class PushTools(IDbContextFactory<CoreDbContext> factory, IHttpContextAccessor http)
{
    internal const string RegisterTool = "register_push_device";
    internal const string StatusTool = "get_push_device_status";
    private const int MaximumTokenLength = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Enrollment(bool Enrolled, string? Provider, bool PermissionGranted);

    private sealed record Status(string Provider, bool PermissionGranted, DateTimeOffset UpdatedAt);

    /// <summary>Saves this session's push token, or records that the OS notification permission is off.</summary>
    /// <param name="provider">The push provider. Only <c>fcm</c> (Android) is supported now.</param>
    /// <param name="permissionGranted">Whether the OS currently allows notifications for the app.</param>
    /// <param name="token">The provider-issued device token. Required when permission is granted.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The saved enrollment state, never the token.</returns>
    [
        McpServerTool(Name = RegisterTool),
        Description(
            "Enroll this phone session for push notifications. Send the provider token when notifications are allowed, or permissionGranted false when the OS blocks them."
        )
    ]
    public Task<string> Register(
        string provider,
        bool permissionGranted,
        string? token = null,
        CancellationToken ct = default
    ) => ToolErrors.RunAsync(RegisterTool, async () =>
        {
            var session = MobileSession.Require(http.HttpContext);
            if (provider != "fcm")
                throw new ToolException(
                    "Only the fcm provider is supported for push enrollment now. Send provider fcm from the Android app; iOS enrollment is not available yet."
                );
            token = token?.Trim();
            if (permissionGranted)
            {
                if (
                    string.IsNullOrEmpty(token)
                    || token.Length > MaximumTokenLength
                    || token.Any(char.IsControl)
                )
                    throw new ToolException(
                        "A push token of 1 to 4096 characters is required when notifications are allowed. Request a fresh token from the provider and retry."
                    );
            }
            else
                token = null;

            await using var db = await factory.CreateDbContextAsync(ct);
            var stored = await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO core.push_registration ("Id","HouseholdId","PersonId","AccountId","SessionId","Provider","Token","PermissionGranted","UpdatedAt")
                SELECT {Guid.NewGuid()},s."HouseholdId",s."PersonId",s."AccountId",s."Id",{provider},{token},{permissionGranted},now()
                FROM core.mobile_session s
                WHERE s."Id"={session.Id} AND s."AccountId"={session.AccountId} AND s."PersonId"={session.PersonId} AND s."RevokedAt" IS NULL
                ON CONFLICT ("SessionId") DO UPDATE SET "Provider"=EXCLUDED."Provider","Token"=EXCLUDED."Token",
                    "PermissionGranted"=EXCLUDED."PermissionGranted","UpdatedAt"=now()
                """,
                ct
            );
            if (stored == 0)
                throw new UnauthorizedAccessException(
                    "This mobile session is no longer active. Sign in again, then register for notifications."
                );
            if (token is not null)
                // A phone shared by two logins must notify only the session that holds the token now.
                await db.Database.ExecuteSqlAsync(
                    $"""
                    DELETE FROM core.push_registration
                    WHERE "Provider"={provider} AND "Token"={token} AND "SessionId"<>{session.Id}
                    """,
                    ct
                );
            return JsonSerializer.Serialize(new { provider, permissionGranted }, Json);
        });

    /// <summary>Reports this session's enrollment so the app can show permission recovery steps.</summary>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The enrollment state, or <c>enrolled:false</c>.</returns>
    [
        McpServerTool(Name = StatusTool, ReadOnly = true),
        Description(
            "Read whether this phone session is enrolled for push and whether notification permission is on."
        )
    ]
    public Task<string> GetStatus(CancellationToken ct = default) =>
        ToolErrors.RunAsync(StatusTool, async () =>
        {
            var session = MobileSession.Require(http.HttpContext);
            await using var db = await factory.CreateDbContextAsync(ct);
            var status = await db
                .Database.SqlQuery<Status>(
                    $"""
                    SELECT "Provider","PermissionGranted","UpdatedAt" FROM core.push_registration
                    WHERE "SessionId"={session.Id} AND "AccountId"={session.AccountId} AND "PersonId"={session.PersonId}
                    """
                )
                .SingleOrDefaultAsync(ct);
            return JsonSerializer.Serialize(
                new Enrollment(
                    status is not null,
                    status?.Provider,
                    status?.PermissionGranted ?? false
                ),
                Json
            );
        });
}
