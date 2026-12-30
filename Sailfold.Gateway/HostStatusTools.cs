using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using Sailfold.Core.Tools;
using ModelContextProtocol.Server;

namespace Sailfold.Gateway;

/// <summary>Reports the home server's storage, services and stored files to an administrator.</summary>
/// <param name="options">Says who the administrators are.</param>
/// <param name="configuration">Says where the status file is.</param>
/// <param name="http">The authenticated request.</param>
/// <param name="time">The clock.</param>
[McpServerToolType]
public sealed class HostStatusTools(
    GatewayOptions options,
    IConfiguration configuration,
    IHttpContextAccessor http,
    TimeProvider time
)
{
    internal const string ToolName = "get_storage_status";
    internal const string FileCheckToolName = "get_file_check";
    private const int ListedProblems = 100;
    private static readonly JsonSerializerOptions Json = ToolJson.Options;

    /// <summary>Whether the tool reports administrator-only host diagnostics.</summary>
    internal static bool IsOperatorTool(string tool) => tool is ToolName or FileCheckToolName;

    internal static bool Available(GatewayOptions config, ClaimsPrincipal? user, string tool) =>
        !IsOperatorTool(tool)
        || user?.Identity?.IsAuthenticated == true
            && GatewayPolicy.AccessOf(user) is not null
            && config.IsHostAdministrator($"{user.FindFirstValue("iss")}|{user.FindFirstValue("sub")}");

    /// <summary>Returns the latest status the host check wrote.</summary>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>JSON with the status and whether it is out of date.</returns>
    [
        McpServerTool(Name = ToolName, ReadOnly = true),
        Description(
            "Administrators only. How the home server is doing: free space per drive, size of each top-level folder, drive health as the operating system reports it, the last successful off-site backup, and whether the media server is answering (mediaServerRunning, null when it is not checked). outOfDate true means the scheduled check has stopped, so the values are old. A folder with complete false is at least that size."
        )
    ]
    public Task<string> GetStorageStatus(CancellationToken ct = default) =>
        ToolErrors.RunAsync(ToolName, async () =>
        {
            if (!Available(options, http.HttpContext?.User, ToolName))
                throw new UnauthorizedAccessException(
                    "Home server status is for administrators. Ask the gateway owner to add your login to Gateway:HostWatch:Administrators."
                );
            HostSnapshot? status;
            try
            {
                status = await HostStatus.ReadAsync(HostStatus.PathFrom(configuration), ct);
            }
            catch (InvalidOperationException ex)
            {
                throw new ToolException(ex.Message);
            }
            if (status is null)
                throw new ToolException(
                    "No home server status has been recorded. On the host, run scripts/watch-host.ps1 -Register from an elevated prompt (docs/operations.md), then ask again."
                );
            return JsonSerializer.Serialize(
                new { outOfDate = time.GetUtcNow() - status.CheckedAt > HostStatus.StaleAfter, status },
                Json
            );
        });

    /// <summary>Returns the latest report of the stored-file check.</summary>
    /// <param name="offset">How many problems to skip, from the previous reply's <c>nextOffset</c>.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>JSON with when it ran, how many files it checked and what did not check out.</returns>
    [
        McpServerTool(Name = FileCheckToolName, ReadOnly = true),
        Description(
            "Administrators only. The last daily check of stored documents, call recordings and attached photos and videos against their recorded fingerprints. Each problem is missing, altered (damaged or changed) or unreadable, with the record kind and id, its path in the store and the next step. No uploaded file names. outOfDate true means the check has stopped. One reply lists at most 100 problems; while nextOffset is not null, call again with it as offset, and start over if checkedAt changes. The check only reads; it never repairs or deletes."
        )
    ]
    public Task<string> GetFileCheck(int offset = 0, CancellationToken ct = default) =>
        ToolErrors.RunAsync(FileCheckToolName, async () =>
        {
            if (!Available(options, http.HttpContext?.User, FileCheckToolName))
                throw new UnauthorizedAccessException(
                    "The stored-file check is for administrators. Ask the gateway owner to add your login to Gateway:HostWatch:Administrators."
                );
            if (offset < 0)
                throw new ToolException(
                    $"offset was {offset}; it cannot be negative. Leave it out for the first problems, or pass the nextOffset of the previous reply."
                );
            FileCheckReport? report;
            try
            {
                report = await FileCheck.ReadReportAsync(FileCheck.ReportPath(configuration), ct);
            }
            catch (InvalidOperationException ex)
            {
                throw new ToolException(ex.Message);
            }
            if (report is null)
                throw new ToolException(
                    "No file check has finished yet. It starts with the Gateway and takes longer the more is stored; ask again later. If it stays missing, look for FileCheckWorker in the Gateway log."
                );
            return JsonSerializer.Serialize(
                new
                {
                    // The worker looks every hour, so an hour or two late is normal.
                    outOfDate = time.GetUtcNow() - report.CheckedAt > FileCheck.Interval + TimeSpan.FromHours(2),
                    report.CheckedAt,
                    report.DurationSeconds,
                    report.FilesChecked,
                    problemCount = report.Problems.Count,
                    nextOffset = report.Problems.Count - offset > ListedProblems ? offset + ListedProblems : (int?)null,
                    problems = report.Problems.Skip(offset).Take(ListedProblems).Select(p => new
                    {
                        p.Condition,
                        p.Kind,
                        p.Id,
                        p.StoragePath,
                        p.Cause,
                        nextStep = FileCheck.NextStep(p.Condition),
                    }),
                },
                Json
            );
        });
}
