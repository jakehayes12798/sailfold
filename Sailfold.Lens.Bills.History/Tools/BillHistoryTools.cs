using System.ComponentModel;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Lens.Bills.Services;
using ModelContextProtocol.Server;
using Npgsql;

namespace Sailfold.Lens.Bills.Tools;

/// <summary>Exposes database-only bill history, on the host and through the gateway.</summary>
/// <param name="history">The stored bill observations.</param>
/// <param name="access">Who may read them where this server runs.</param>
[McpServerToolType]
public sealed class BillHistoryTools(BillHistory history, IBillHistoryAccess access)
{
    private const string ToolName = "list_bill_history";

    /// <summary>Returns stored bill history without a live provider refresh.</summary>
    /// <param name="limit">How many observations to return, 1 to 250.</param>
    /// <returns>The observations as JSON, newest refresh first.</returns>
    /// <exception cref="ModelContextProtocol.McpException">
    /// The caller may not read bill history, the limit is out of range, or the database has no readable bills schema.
    /// </exception>
    [McpServerTool(Name = ToolName, ReadOnly = true)]
    [Description(
        "Lists up to 250 recent stored household bill observations without contacting bill providers. Each fetchedAt says how old a value is. Through the gateway only adult household members may call it."
    )]
    public Task<string> ListBillHistoryAsync(int limit = 50) =>
        ToolErrors.RunAsync(ToolName, async () =>
        {
            await access.RequireAsync(ToolName);
            try
            {
                return JsonSerializer.Serialize(await history.ReadAsync(limit), ToolJson.Options);
            }
            catch (PostgresException ex)
                when (ex.SqlState
                        is PostgresErrorCodes.UndefinedTable
                            or PostgresErrorCodes.InvalidSchemaName
                            or PostgresErrorCodes.InsufficientPrivilege
                )
            {
                throw new ToolException(
                    $"{ToolName} could not read bills.observations (PostgreSQL {ex.SqlState}: {ex.MessageText}). The bills schema is missing or this server's database role may not read it. Next step: the household administrator runs the gateway with --migrate (or the Bills Lens with --migrate) and then re-runs scripts/install-gateway-service.ps1, which grants the read access.",
                    ex
                );
            }
        });
}
