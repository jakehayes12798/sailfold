using System.Diagnostics;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Gateway;

/// <summary>One stored file and the fingerprint the database records for it.</summary>
/// <param name="Kind"><c>document</c>, <c>recording</c> or <c>attachment</c>.</param>
/// <param name="Id">The row's id.</param>
/// <param name="ContentType">The media type, which says how an attachment is stored.</param>
/// <param name="Sha256">SHA-256 of the unencrypted bytes.</param>
/// <param name="SizeBytes">The unencrypted size.</param>
/// <param name="StoragePath">The path within the store. It is named by fingerprint, never by the uploaded file name.</param>
internal sealed record StoredFile(
    string Kind,
    Guid Id,
    string ContentType,
    string Sha256,
    long SizeBytes,
    string StoragePath
);

/// <summary>A stored file that did not check out.</summary>
/// <param name="Condition"><see cref="FileCheck.Missing">missing</see>, <see cref="FileCheck.Altered">altered</see> or <see cref="FileCheck.Unreadable">unreadable</see>.</param>
/// <param name="Kind">The kind of record.</param>
/// <param name="Id">The record's id.</param>
/// <param name="StoragePath">The path within the store folder for that kind.</param>
/// <param name="Cause">What was seen.</param>
internal sealed record FileProblem(string Condition, string Kind, Guid Id, string StoragePath, string Cause);

/// <summary>The result of one pass over every stored file. It holds no file names.</summary>
/// <param name="CheckedAt">When the pass finished.</param>
/// <param name="DurationSeconds">How long it took.</param>
/// <param name="FilesChecked">How many files the database listed.</param>
/// <param name="Problems">Those that did not check out.</param>
internal sealed record FileCheckReport(
    DateTimeOffset CheckedAt,
    double DurationSeconds,
    int FilesChecked,
    IReadOnlyList<FileProblem> Problems
);

/// <summary>
/// Compares every document, call recording and attached photo or video with the fingerprint recorded for it. It only reads:
/// nothing is repaired, moved or deleted.
/// </summary>
/// <param name="files">The document codec.</param>
/// <param name="documentRoot">The folder of documents and recordings.</param>
/// <param name="attachmentRoot">The folder of attached photos and videos.</param>
internal sealed class FileCheck(DocumentFiles files, string documentRoot, string attachmentRoot)
{
    internal const string Missing = "missing";
    internal const string Altered = "altered";
    internal const string Unreadable = "unreadable";

    /// <summary>A report older than this is replaced by a new pass.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private const string Document = "document";
    private const string Recording = "recording";
    private const string Attached = "attachment";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>What to do about each condition.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>The next step.</returns>
    internal static string NextStep(string condition) =>
        condition switch
        {
            Missing =>
                "Restore the file from backup (docs/restore-and-migrate.md) to the same path in its store folder, or upload or import the original again. If every file is missing, check GuardianEye:Documents:Root and GuardianEye:Attachments:Root and that the drive is connected.",
            Altered =>
                "Restore the file from backup (docs/restore-and-migrate.md) over the changed one. If every encrypted file fails, check that the original document encryption key is configured before restoring anything.",
            _ => "Check the drive, the Gateway service account's permission to the store folder and the document encryption key, then wait for the next check.",
        };

    /// <summary>Where the report is kept: <c>Gateway:FileCheck:ReportPath</c>, or <c>file-check.json</c> beside the Gateway log.</summary>
    /// <param name="configuration">The Gateway's configuration.</param>
    /// <returns>The path.</returns>
    internal static string ReportPath(IConfiguration configuration) =>
        configuration["Gateway:FileCheck:ReportPath"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(
                Path.GetDirectoryName(
                    configuration["GuardianEye:Logging:FilePath"] ?? "C:/Dev/logs/guardianeye-gateway.log"
                ) ?? "",
                "file-check.json"
            );

    /// <summary>Reads the last report.</summary>
    /// <param name="path">The file.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The report, or null when none has been written.</returns>
    /// <exception cref="InvalidOperationException">The file cannot be read or is not a report.</exception>
    internal static async Task<FileCheckReport?> ReadReportAsync(string path, CancellationToken ct)
    {
        const string NextStep =
            "Check the Gateway account can read and write it, or delete it so the next hourly pass writes a new one.";
        try
        {
            if (!File.Exists(path))
                return null;
            var report = JsonSerializer.Deserialize<FileCheckReport>(await File.ReadAllTextAsync(path, ct), Json);
            return report is { Problems: not null }
                ? report
                : throw new InvalidOperationException($"The file check report is incomplete. {NextStep}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidOperationException(
                $"The file check report could not be read ({ex.GetType().Name}). {NextStep}",
                ex
            );
        }
    }

    /// <summary>Writes a report beside the target and then moves it, so a reader never sees half of one.</summary>
    /// <param name="path">The file.</param>
    /// <param name="report">The report.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>A task.</returns>
    internal static async Task WriteReportAsync(string path, FileCheckReport report, CancellationToken ct)
    {
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(report, Json), ct);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Lists every file the database says is stored.</summary>
    /// <param name="db">The core database.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The files.</returns>
    internal static async Task<List<StoredFile>> ListAsync(CoreDbContext db, CancellationToken ct) =>
        [
            .. await db
                .SourceDocuments.AsNoTracking()
                .Select(d => new StoredFile(Document, d.Id, d.ContentType, d.Sha256, d.SizeBytes, d.StoragePath))
                .ToListAsync(ct),
            .. await db
                .CallRecordings.AsNoTracking()
                .Select(r => new StoredFile(Recording, r.Id, r.ContentType, r.Sha256, r.SizeBytes, r.StoragePath))
                .ToListAsync(ct),
            .. await db
                .Attachments.AsNoTracking()
                .Select(a => new StoredFile(Attached, a.Id, a.ContentType, a.Sha256, a.SizeBytes, a.StoragePath))
                .ToListAsync(ct),
        ];

    /// <summary>Checks one file.</summary>
    /// <param name="file">The file and its recorded fingerprint.</param>
    /// <returns>What is wrong, or null when it matches.</returns>
    internal async Task<FileProblem?> CheckAsync(StoredFile file)
    {
        try
        {
            if (file.Kind == Attached)
                await AttachmentStore.VerifyAsync(
                    files,
                    attachmentRoot,
                    new Attachment
                    {
                        ContentType = file.ContentType,
                        Sha256 = file.Sha256,
                        SizeBytes = file.SizeBytes,
                        StoragePath = file.StoragePath,
                    }
                );
            else
                await files.ReadAsync(DocumentFiles.ResolveStoredPath(documentRoot, file.StoragePath), file.Sha256);
            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Problem(Missing, "No file is at its recorded path.");
        }
        catch (DocumentFileException ex)
        {
            return Problem(Altered, ex.Message);
        }
        catch (Exception ex)
        {
            // The exception's own text can hold a full host path, so only its type and code are kept.
            return Problem(Unreadable, $"Reading it failed ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
        }

        FileProblem Problem(string condition, string cause) =>
            new(condition, file.Kind, file.Id, file.StoragePath, cause);
    }

    /// <summary>Checks every listed file, one at a time so playback keeps its share of the drive.</summary>
    /// <param name="list">Lists the files the database records now.</param>
    /// <param name="time">The clock.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The report.</returns>
    internal async Task<FileCheckReport> RunAsync(
        Func<CancellationToken, Task<List<StoredFile>>> list,
        TimeProvider time,
        CancellationToken ct
    )
    {
        var timer = Stopwatch.StartNew();
        var listed = await list(ct);
        List<FileProblem> problems = [];
        foreach (var file in listed)
        {
            ct.ThrowIfCancellationRequested();
            if (await CheckAsync(file) is { } problem)
                problems.Add(problem);
        }
        // A record deleted or replaced while the pass ran is not damage.
        if (problems.Count > 0)
        {
            var current = (await list(ct)).Select(f => (f.Kind, f.Id, f.StoragePath)).ToHashSet();
            problems.RemoveAll(p => !current.Contains((p.Kind, p.Id, p.StoragePath)));
        }
        return new FileCheckReport(time.GetUtcNow(), Math.Round(timer.Elapsed.TotalSeconds, 1), listed.Count, problems);
    }

    /// <summary>The alert conditions a report settles. No text names a file or a path.</summary>
    /// <param name="report">The report.</param>
    /// <returns>Key, whether the problem is present, and the texts.</returns>
    internal static IReadOnlyList<(string Key, bool Active, string Problem, string Recovery)> Conditions(
        FileCheckReport report
    ) =>
        [
            .. new[]
            {
                (Missing, "Home server: a stored file is missing.", "Home server: no stored file is missing now."),
                (Altered, "Home server: a stored file is damaged or changed.", "Home server: no stored file is damaged or changed now."),
                (Unreadable, "Home server: a stored file could not be read.", "Home server: every stored file can be read again."),
            }.Select(c =>
                ("files:" + c.Item1, report.Problems.Any(p => p.Condition == c.Item1), c.Item2, c.Item3)
            ),
        ];
}

/// <summary>
/// Every hour, runs the file check when the last report is a day old, then records its conditions as alerts.
/// <see cref="HostWatchWorker">HostWatchWorker</see> delivers them.
/// </summary>
/// <param name="check">The check.</param>
/// <param name="factory">The core database.</param>
/// <param name="reportPath">Where the report is kept.</param>
/// <param name="alerts">Alert state.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
internal sealed class FileCheckWorker(
    FileCheck check,
    IDbContextFactory<CoreDbContext> factory,
    string reportPath,
    HostAlerts alerts,
    TimeProvider time,
    ILogger<FileCheckWorker> logger
) : PeriodicWorker(time, logger, TimeSpan.FromHours(1))
{
    /// <inheritdoc />
    protected override string FailureHelp =>
        "Stored files may not have been checked. Check the database connection, that the Gateway account can write file-check.json and that the HostAlerts core migration is applied.";

    /// <inheritdoc />
    protected override async Task RunPassAsync(CancellationToken cancellationToken)
    {
        FileCheckReport? report = null;
        try
        {
            report = await FileCheck.ReadReportAsync(reportPath, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "The last file check report is unusable, so the files are checked again.");
        }
        if (report is null || Clock.GetUtcNow() - report.CheckedAt >= FileCheck.Interval)
        {
            report = await check.RunAsync(
                async ct =>
                {
                    await using var db = await factory.CreateDbContextAsync(ct);
                    return await FileCheck.ListAsync(db, ct);
                },
                Clock,
                cancellationToken
            );
            await FileCheck.WriteReportAsync(reportPath, report, cancellationToken);
            logger.LogInformation(
                "File check: {Checked} files, {Problems} problems, {Seconds} seconds.",
                report.FilesChecked,
                report.Problems.Count,
                report.DurationSeconds
            );
            foreach (var problem in report.Problems)
                logger.LogWarning(
                    "Stored {Kind} {Id} is {Condition}: {Cause} {NextStep}",
                    problem.Kind,
                    problem.Id,
                    problem.Condition,
                    problem.Cause,
                    FileCheck.NextStep(problem.Condition)
                );
        }
        var now = Clock.GetUtcNow();
        foreach (var (key, active, problem, recovery) in FileCheck.Conditions(report))
            await alerts.SetAsync(key, active, problem, recovery, now, cancellationToken);
    }
}
