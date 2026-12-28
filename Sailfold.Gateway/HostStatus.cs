using System.Text.Json;
using Sailfold.Core.Logging;
using Sailfold.Data;

namespace Sailfold.Gateway;

/// <summary>Free space on one drive.</summary>
/// <param name="Name">The drive, for example <c>D:</c>.</param>
/// <param name="TotalBytes">Its size.</param>
/// <param name="FreeBytes">Free space.</param>
/// <param name="Low">Whether the check found free space under its threshold.</param>
internal sealed record DriveStatus(string Name, long TotalBytes, long FreeBytes, bool Low);

/// <summary>A physical drive's health as the operating system reports it.</summary>
/// <param name="Name">The drive model.</param>
/// <param name="Type">SSD, HDD or unspecified.</param>
/// <param name="Status">For example <c>Healthy</c>.</param>
internal sealed record DriveHealth(string Name, string Type, string Status);

/// <summary>The size of one top-level folder.</summary>
/// <param name="Drive">The drive it is on.</param>
/// <param name="Name">The folder name.</param>
/// <param name="Bytes">The size of what could be read.</param>
/// <param name="Complete">False when part of it could not be read, so the size is a minimum.</param>
internal sealed record FolderUsage(string Drive, string Name, long Bytes, bool Complete);

/// <summary>The off-site backup.</summary>
/// <param name="LastSuccess">When it last succeeded, or null when none is recorded.</param>
/// <param name="Stale">Whether that is older than allowed.</param>
internal sealed record BackupStatus(DateTimeOffset? LastSuccess, bool Stale);

/// <summary>What <c>scripts/watch-host.ps1</c> last wrote.</summary>
/// <param name="CheckedAt">When it ran.</param>
/// <param name="Drives">Fixed drives.</param>
/// <param name="DriveHealth">Physical drive health, or null when it could not be read.</param>
/// <param name="Backup">The off-site backup, or null when it is not checked.</param>
/// <param name="FoldersCheckedAt">When folder sizes were added up, or null before the first scan.</param>
/// <param name="Folders">Top-level folder sizes.</param>
/// <param name="Problems">What the check could not read, with the next step.</param>
/// <param name="MediaServerRunning">Whether the media server answered, or null when it is not checked.</param>
internal sealed record HostSnapshot(
    DateTimeOffset CheckedAt,
    IReadOnlyList<DriveStatus> Drives,
    IReadOnlyList<DriveHealth>? DriveHealth,
    BackupStatus? Backup,
    DateTimeOffset? FoldersCheckedAt,
    IReadOnlyList<FolderUsage>? Folders,
    IReadOnlyList<string>? Problems,
    bool? MediaServerRunning = null
);

/// <summary>Reads the status file and turns it into alert conditions.</summary>
internal static class HostStatus
{
    /// <summary>A status older than this means the check has stopped running.</summary>
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Where the status file is: <c>Gateway:HostWatch:StatusPath</c>, or <c>host-status.json</c> beside the Gateway log.</summary>
    /// <param name="configuration">The Gateway's configuration.</param>
    /// <returns>The path.</returns>
    internal static string PathFrom(IConfiguration configuration) =>
        configuration["Gateway:HostWatch:StatusPath"] is { Length: > 0 } configured
            ? configured
            : BesideLog(configuration, "host-status.json");

    /// <summary>A file in the folder the Gateway log is written to.</summary>
    /// <param name="configuration">The Gateway's configuration.</param>
    /// <param name="fileName">The file's name.</param>
    /// <returns>The path.</returns>
    internal static string BesideLog(IConfiguration configuration, string fileName) =>
        Path.Combine(
            Path.GetDirectoryName(
                SerilogSetup.ResolveLogPath(
                    configuration["GuardianEye:Logging:FilePath"] ?? "C:/Dev/logs/guardianeye-gateway.log"
                )
            ) ?? "",
            fileName
        );

    /// <summary>Reads the status file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The status, or null when the file does not exist.</returns>
    /// <exception cref="InvalidOperationException">The file cannot be read or is not a status file.</exception>
    internal static async Task<HostSnapshot?> ReadAsync(string path, CancellationToken ct)
    {
        const string NextStep =
            "Run scripts/watch-host.ps1 on the host and check the Gateway account can read the file.";
        try
        {
            if (!File.Exists(path))
                return null;
            var snapshot = JsonSerializer.Deserialize<HostSnapshot>(await File.ReadAllTextAsync(path, ct), Json);
            return snapshot is { Drives: not null }
                ? snapshot
                : throw new InvalidOperationException($"The host status file has no drives. {NextStep}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidOperationException(
                $"The host status file could not be read ({ex.GetType().Name}). {NextStep}",
                ex
            );
        }
    }

    /// <summary>
    /// The conditions a status settles, each with its alert texts. A value the check could not tell is left out, so it
    /// neither raises nor clears an alert. A stale status settles only that the check stopped.
    /// </summary>
    /// <param name="snapshot">The status.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>Key, whether the problem is present, and the texts. None holds a file or folder name.</returns>
    internal static IReadOnlyList<(string Key, bool Active, string Problem, string Recovery)> Conditions(
        HostSnapshot snapshot,
        DateTimeOffset now
    )
    {
        var stale = now - snapshot.CheckedAt > StaleAfter;
        List<(string, bool, string, string)> conditions =
        [
            (
                "watch",
                stale,
                "Home server: the storage and service check has stopped reporting.",
                "Home server: the storage and service check is reporting again."
            ),
        ];
        if (stale)
            return conditions;
        foreach (var drive in snapshot.Drives)
        {
            // Only a drive letter is repeated, never a mount path, which could name a folder.
            var name = drive.Name is [var letter, ':'] && char.IsAsciiLetter(letter) ? $"drive {drive.Name}" : "a drive";
            conditions.Add(
                (
                    "space:" + drive.Name,
                    drive.Low,
                    $"Home server: {name} is low on space.",
                    $"Home server: {name} has enough space again."
                )
            );
        }
        if (snapshot.Backup is { } backup)
            conditions.Add(
                (
                    "backup",
                    backup.Stale,
                    "Home server: the off-site backup is out of date.",
                    "Home server: the off-site backup is up to date again."
                )
            );
        if (snapshot.MediaServerRunning is { } running)
            conditions.Add(
                (
                    "media-server",
                    !running,
                    "Home server: the media server is not answering.",
                    "Home server: the media server is answering again."
                )
            );
        return conditions;
    }
}

/// <summary>Every minute, records the conditions in the status file as alerts and delivers what is due.</summary>
/// <param name="path">The status file.</param>
/// <param name="alerts">Alert state and delivery.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
internal sealed class HostWatchWorker(
    string path,
    HostAlerts alerts,
    TimeProvider time,
    ILogger<HostWatchWorker> logger
) : PeriodicWorker(time, logger, TimeSpan.FromMinutes(1))
{
    /// <inheritdoc />
    protected override string FailureHelp =>
        "Home server alerts may be late. Check scripts/watch-host.ps1, the status file and that the HostAlerts core migration is applied.";

    /// <inheritdoc />
    protected override async Task RunPassAsync(CancellationToken cancellationToken)
    {
        var now = Clock.GetUtcNow();
        // No file means the watch was never set up, which is not a failure.
        if (await HostStatus.ReadAsync(path, cancellationToken) is { } snapshot)
            foreach (var (key, active, problem, recovery) in HostStatus.Conditions(snapshot, now))
                await alerts.SetAsync(key, active, problem, recovery, now, cancellationToken);
        var (sent, failed) = await alerts.DeliverAsync(now, cancellationToken);
        if (sent > 0 || failed > 0)
            logger.LogInformation("Home server alerts: {Sent} sent, {Failed} failed.", sent, failed);
    }
}
