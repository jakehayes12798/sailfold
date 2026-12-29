using Sailfold.Core;
using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health.Tools;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Npgsql;

namespace Sailfold.Gateway;

/// <summary>Controls the member's own foreground reminder monitor. No third-party actions are available.</summary>
[McpServerToolType]
public sealed class MonitorTools(
    IDbContextFactory<CoreDbContext> factory,
    IHttpContextAccessor http,
    HealthTools health,
    TimeProvider clock
)
{
    internal sealed record Entry(
        Guid Version,
        string State,
        string Operation,
        int IntervalDays,
        DateTimeOffset At,
        DateTimeOffset? LastCheck
    );

    internal const string InspectTool = "get_mobile_authority";
    internal const string ChangeTool = "change_mobile_monitor";
    internal const string RunTool = "run_mobile_monitor";
    private static readonly JsonSerializerOptions Json = ToolJson.Options;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private static IQueryable<Entry> History(CoreDbContext db, MemberSession owner) =>
        db.Database.SqlQuery<Entry>(
            $"""
            SELECT version AS "Version",state AS "State",operation AS "Operation",interval_days AS "IntervalDays",created_at AS "At",last_check AS "LastCheck"
            FROM mobile.monitor_event WHERE account_id={owner.AccountId} AND person_id={owner.PersonId}
            ORDER BY sequence DESC LIMIT 20
            """
        );

    internal static async Task<PersonAccount> LockOwnerAsync(
        CoreDbContext db,
        MemberSession caller,
        CancellationToken ct
    )
    {
        // Serialize consent, checks, and confirmed actions across all devices. Never accept a person from the client.
        var accounts = await db
            .PersonAccounts.FromSql(
                $"""
                SELECT * FROM core.person_account
                WHERE id={caller.AccountId} AND person_id={caller.PersonId} AND login={AuditContext.Current.Actor}
                FOR UPDATE
                """
            )
            .AsNoTracking()
            .ToListAsync(ct);
        return accounts.SingleOrDefault()
            ?? throw new UnauthorizedAccessException(
                "The login link for this session changed. Sign in again before managing automation or approvals."
            );
    }

    internal static async Task<Entry?> CurrentAsync(
        CoreDbContext db,
        MemberSession caller,
        CancellationToken ct
    ) => (await History(db, caller).ToListAsync(ct)).FirstOrDefault();

    internal static Task<int> AppendAsync(
        CoreDbContext db,
        MemberSession caller,
        Entry entry,
        CancellationToken ct
    ) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO mobile.monitor_event (version,person_id,account_id,session_id,state,operation,interval_days,created_at,last_check)
            VALUES ({entry.Version},{caller.PersonId},{caller.AccountId},{caller.Id},{entry.State},{entry.Operation},{entry.IntervalDays},{entry.At},{entry.LastCheck})
            """,
            ct
        );

    /// <summary>Shows the exact scope and recent decisions for this member.</summary>
    [
        McpServerTool(Name = InspectTool, ReadOnly = true),
        Description("Show your personal reminder monitor, pending consent and action history.")
    ]
    public Task<string> Inspect(CancellationToken ct) =>
        ToolErrors.RunAsync(InspectTool, async () =>
        {
            var caller = MemberSession.Require(http.HttpContext);
            await using var db = await factory.CreateDbContextAsync(ct);
            if (
                !await db.PersonAccounts.AnyAsync(
                    a =>
                        a.Id == caller.AccountId
                        && a.PersonId == caller.PersonId
                        && a.Login == AuditContext.Current.Actor,
                    ct
                )
            )
                throw new UnauthorizedAccessException(
                    "The login link for this session changed. Sign in again before inspecting automation."
                );
            var history = await History(db, caller).ToListAsync(ct);
            var latest = history.FirstOrDefault();
            return JsonSerializer.Serialize(
                new
                {
                    scope = "Health · my opted-in care reminders due today (the household's day) or overdue.",
                    trigger = "When I open Home. Only show a count here. No messages or record changes.",
                    version = latest?.Version ?? Guid.Empty,
                    state = latest?.State ?? "off",
                    intervalDays = latest?.IntervalDays,
                    expiresAt = latest?.State == "pending"
                        ? latest.At + Lifetime
                        : (DateTimeOffset?)null,
                    history = history.Select(e => new
                    {
                        e.Operation,
                        e.At,
                        e.IntervalDays,
                        reference = e.Operation == "check failed" ? e.Version.ToString("N") : null,
                    }),
                },
                Json
            );
        });

    /// <summary>Applies an explicit decision to a specific version of the personal monitor.</summary>
    [
        McpServerTool(Name = ChangeTool),
        Description(
            "Prepare a daily or weekly reminder check, approve or deny that pending version, pause, revoke, or emergency-stop all foreground monitors on your own login."
        )
    ]
    public Task<string> Change(string operation, Guid version, CancellationToken ct) =>
        ToolErrors.RunAsync(ChangeTool, () => Apply(operation, version, false, ct));

    /// <summary>Checks only the signed-in member's own opted-in reminders when due under current consent.</summary>
    [
        McpServerTool(Name = RunTool),
        Description(
            "Run the foreground reminder monitor only if the signed-in member has approved it and the interval elapsed."
        )
    ]
    public Task<string> Check(CancellationToken ct) =>
        ToolErrors.RunAsync(RunTool, () => Apply("check", null, true, ct));

    private async Task<string> Apply(
        string operation,
        Guid? version,
        bool check,
        CancellationToken ct
    )
    {
        var caller = MemberSession.Require(http.HttpContext);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await LockOwnerAsync(db, caller, ct);
        var previous = await CurrentAsync(db, caller, ct);
        var now = clock.GetUtcNow();
        var state = previous?.State ?? "off";
        var last = previous?.LastCheck;
        var days = previous?.IntervalDays ?? 1;
        int? due = null;
        string? failure = null;
        var next = Guid.NewGuid();
        if (check)
        {
            if (state != "active" || (last is { } at && now < at.AddDays(days)))
                return "[]";
            try
            {
                due = await health.CountPersonalRemindersDue(
                    caller.PersonId,
                    clock.DateOf(now)
                );
                last = now;
                operation = "checked";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var fault = ex.GetBaseException();
                failure = fault switch
                {
                    PostgresException pg => "database-" + pg.SqlState,
                    NpgsqlException => "database-connection",
                    JsonException => "invalid-source-json",
                    UnauthorizedAccessException => "health-access-denied",
                    _ => "source-" + fault.GetType().Name,
                };
                Serilog.Log.Warning(
                    "Personal reminder check paused. Reference {Reference}, reason {Reason}, gateway audit request {RequestId}. Check Health access and reminder sources before reapproval.",
                    next.ToString("N"),
                    failure,
                    AuditContext.Current.RequestId
                );
                // No automatic retry on ambiguous results. Require the owner to review the failure.
                state = "paused";
                operation = "check failed";
            }
        }
        else
        {
            if (operation != "emergency" && version != (previous?.Version ?? Guid.Empty))
                throw new ToolException(
                    "Consent changed on another device. Refresh the authority center before deciding."
                );
            state = operation switch
            {
                "daily" or "weekly" when state != "active" => "pending",
                "approve"
                    when state == "pending"
                        && now >= previous!.At
                        && now < previous.At + Lifetime => "active",
                "deny" when state == "pending" => "revoked",
                "pause" when state == "active" => "paused",
                "revoke" when state is "active" or "paused" or "pending" or "emergency" =>
                    "revoked",
                "emergency" => "emergency",
                _ => throw new ToolException(
                    "The requested transition is invalid or the approval expired. Refresh and prepare a new proposal."
                ),
            };
            if (operation is "daily" or "weekly")
                days = operation == "daily" ? 1 : 7;
        }
        await AppendAsync(
            db,
            caller,
            new(next, state, operation, days, now, last),
            ct
        );
        await transaction.CommitAsync(ct);
        return check
            ? JsonSerializer.Serialize(
                new[]
                {
                    new
                    {
                        due,
                        state,
                        reference = failure is null ? null : next.ToString("N"),
                    },
                },
                Json
            )
            : JsonSerializer.Serialize(new { version = next, state }, Json);
    }
}
