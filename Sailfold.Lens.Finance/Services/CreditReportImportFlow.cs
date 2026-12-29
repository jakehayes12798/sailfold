using Sailfold.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Data;
using Sailfold.Lens.Finance.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using Npgsql;

namespace Sailfold.Lens.Finance.Services;

/// <summary>Information needed to render the temporary review page.</summary>
/// <param name="DraftToken">The short-lived bearer token for the review draft.</param>
/// <param name="Bureau">The detected bureau.</param>
/// <param name="ReportDate">The report date detected from the PDF, if present.</param>
/// <param name="Pages">The sanitized text pages to show the reviewer.</param>
/// <param name="Sections">Best-effort section and label/value extraction.</param>
/// <param name="ExpiresAt">When the draft expires if it is not confirmed.</param>
/// <param name="PersonName">Whose records saving adds the report to.</param>
public sealed record CreditReportPreview(
    string DraftToken,
    string Bureau,
    DateOnly? ReportDate,
    IReadOnlyList<string> Pages,
    IReadOnlyList<CreditReportSection> Sections,
    DateTimeOffset ExpiresAt,
    string PersonName = ""
);

/// <summary>Result of confirming a report draft.</summary>
/// <param name="ReportId">The saved or already-existing report identifier.</param>
/// <param name="WasDuplicate">Whether an identical reviewed report already existed.</param>
public sealed record CreditReportImportCompletion(Guid ReportId, bool WasDuplicate);

/// <summary>Creates single-use links and handles temporary credit-report review drafts.</summary>
public sealed class CreditReportImportFlow
{
    /// <summary>Maximum uploaded PDF size in bytes.</summary>
    public const int MaximumPdfBytes = 25 * 1024 * 1024;

    /// <summary>Lifetime for upload links and unconfirmed drafts.</summary>
    public static readonly TimeSpan DraftLifetime = TimeSpan.FromMinutes(15);

    private readonly IDbContextFactory<FinanceDbContext> _financeFactory;
    private readonly AccessService _access;
    private readonly IMemoryCache _cache;
    private readonly CreditReportPdfParser _parser;
    private readonly LiabilityLedger _liabilities;
    private readonly string _publicUrl;
    private readonly TimeProvider _clock;

    private sealed record Pending<T>(T Value, DateTimeOffset ExpiresAt);

    private DateTimeOffset Keep<T>(string key, T value)
    {
        var expiresAt = _clock.GetUtcNow().Add(DraftLifetime);
        var expiry = new CancellationTokenSource(DraftLifetime, _clock);
        _cache.Set(
            key,
            new Pending<T>(value, expiresAt),
            new MemoryCacheEntryOptions()
                .AddExpirationToken(new CancellationChangeToken(expiry.Token))
                .RegisterPostEvictionCallback(static (_, _, _, state) =>
                    ((CancellationTokenSource)state!).Dispose(), expiry)
        );
        return expiresAt;
    }

    private T? ReadLive<T>(string key) where T : class
    {
        if (!_cache.TryGetValue(key, out Pending<T>? pending) || pending is null)
            return null;
        if (pending.ExpiresAt > _clock.GetUtcNow())
            return pending.Value;
        _cache.Remove(key);
        return null;
    }

    /// <summary>Creates a credit-report import flow.</summary>
    /// <param name="financeFactory">Factory for finance data.</param>
    /// <param name="access">Finance access policy.</param>
    /// <param name="cache">Temporary in-memory storage.</param>
    /// <param name="parser">PDF text parser.</param>
    /// <param name="liabilities">The ledger for confirmed report observations.</param>
    /// <param name="publicUrl">The externally reachable HTTPS Gateway address.</param>
    /// <param name="clock">The clock for draft expiry and the household's day; the system clock when null.</param>
    public CreditReportImportFlow(
        IDbContextFactory<FinanceDbContext> financeFactory,
        AccessService access,
        IMemoryCache cache,
        CreditReportPdfParser parser,
        LiabilityLedger liabilities,
        string publicUrl,
        TimeProvider? clock = null
    )
    {
        _financeFactory = financeFactory;
        _access = access;
        _cache = cache;
        _parser = parser;
        _liabilities = liabilities;
        _publicUrl = publicUrl.TrimEnd('/');
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Creates an authorized, single-use upload URL for a person.</summary>
    /// <param name="person">The person's name or <c>me</c>.</param>
    /// <returns>The URL, person name, and expiration time.</returns>
    /// <exception cref="UnauthorizedAccessException">When the caller cannot manage the selected person's report.</exception>
    public async Task<(string Url, string Person, DateTimeOffset ExpiresAt)> StartAsync(
        string? person
    )
    {
        var (subject, caller) = await _access.ResolveAsync(person, "start_credit_report_import");
        if (
            caller.PersonId is not { } callerId
            || !await _access.CanManageAsync(callerId, subject.Id)
        )
        {
            await _access.LogAsync(caller, subject.Id, "start_credit_report_import", "denied", 0);
            throw new UnauthorizedAccessException(
                "Only the person or their active guardian can import this credit report."
            );
        }

        var token = NewToken();
        var expiresAt = Keep(
            LinkKey(token),
            new UploadLink(
                subject.Id,
                subject.Name,
                caller,
                AuditContext.Current
            )
        );
        var url = $"{_publicUrl}/finance/credit-report/import#state={Uri.EscapeDataString(token)}";
        return (url, subject.Name, expiresAt);
    }

    private const string WrongBrowser =
        "Nothing was saved, because this browser is not signed in to the Sailfold web app as the person who asked for this link. Sign in as that person and open the link again. If this server has no web sign-in, the household administrator sets Gateway:Web:ClientId and Gateway:Web:ClientSecretSecretId (docs/web-app.md).";

    private static void RequireRequester(Caller caller, Guid? browserPersonId)
    {
        if (browserPersonId is not { } person || person != caller.PersonId)
            throw new CreditReportImportException(WrongBrowser);
    }

    /// <summary>Whose records a live upload link saves to, told only to the person who asked for it. Does not use the link up.</summary>
    /// <param name="stateToken">The one-use upload link token.</param>
    /// <param name="browserPersonId">The person the browser is signed in as.</param>
    /// <returns>The person's display name.</returns>
    /// <exception cref="CreditReportImportException">When the link is not live or the browser is not the requester's.</exception>
    public string Recipient(string? stateToken, Guid? browserPersonId)
    {
        var link = ReadLive<UploadLink>(LinkKey(NormalizeToken(stateToken))) ?? throw ExpiredLink();
        RequireRequester(link.Caller, browserPersonId);
        return link.SubjectName;
    }

    /// <summary>Refuses an upload whose link is not live, so that its file is not read. Does not use the link up.</summary>
    /// <param name="stateToken">The one-use upload link token.</param>
    /// <param name="browserPersonId">The person the uploading browser is signed in as.</param>
    /// <exception cref="CreditReportImportException">When the token is malformed, unknown, expired or already used.</exception>
    public void RequireActiveUploadLink(string? stateToken, Guid? browserPersonId) =>
        Recipient(stateToken, browserPersonId);

    /// <summary>Refuses a confirmation whose review draft is not live, so that its text is not read. Does not use the draft up.</summary>
    /// <param name="draftToken">The short-lived draft token.</param>
    /// <param name="browserPersonId">The person the confirming browser is signed in as.</param>
    /// <exception cref="CreditReportImportException">When the token is malformed, unknown, expired or already confirmed, or the browser is not the requester's.</exception>
    public void RequireActiveReviewDraft(string? draftToken, Guid? browserPersonId)
    {
        var draft = ReadLive<ReviewDraft>(DraftKey(NormalizeToken(draftToken))) ?? throw ExpiredDraft();
        RequireRequester(draft.Caller, browserPersonId);
    }

    private static CreditReportImportException ExpiredDraft() =>
        new(
            "This review draft has expired or was already confirmed. Upload the report again to create a new draft."
        );

    private static CreditReportImportException ExpiredLink() =>
        new("This upload link has expired or was already used. Ask your assistant for a new link.");

    /// <summary>Extracts a supported report into an in-memory draft, without persisting the source PDF.</summary>
    /// <param name="stateToken">The one-use upload link token.</param>
    /// <param name="pdfBytes">The uploaded PDF bytes; cleared before this method returns.</param>
    /// <param name="browserPersonId">The person the uploading browser is signed in as.</param>
    /// <returns>A short-lived review draft.</returns>
    /// <exception cref="CreditReportImportException">When the link, file, or report is invalid.</exception>
    public async Task<CreditReportPreview> PreviewAsync(
        string? stateToken,
        byte[] pdfBytes,
        Guid? browserPersonId
    )
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        try
        {
            if (pdfBytes.Length == 0)
                throw new CreditReportImportException(
                    "The selected file is empty. Download the AnnualCreditReport.com PDF again and upload that copy."
                );
            if (pdfBytes.Length > MaximumPdfBytes)
                throw new CreditReportImportException(
                    $"The PDF is larger than {MaximumPdfBytes / 1024 / 1024} MB. Choose a smaller AnnualCreditReport.com PDF and try again."
                );
            if (pdfBytes.AsSpan(0, Math.Min(pdfBytes.Length, 1024)).IndexOf("%PDF-"u8) < 0)
                throw new CreditReportImportException(
                    "The selected file does not have a PDF signature. Download the bureau's PDF report and try again."
                );

            var token = NormalizeToken(stateToken);
            var activeLink = ReadLive<UploadLink>(LinkKey(token)) ?? throw ExpiredLink();
            RequireRequester(activeLink.Caller, browserPersonId);
            await activeLink.Gate.WaitAsync();
            try
            {
                if (ReadLive<UploadLink>(LinkKey(token)) is null)
                    throw ExpiredLink();

                using var source = new MemoryStream(pdfBytes, writable: false);
                var parsed = _parser.Parse(source);
                var draftToken = NewToken();
                var draft = new ReviewDraft(
                    activeLink.SubjectId,
                    activeLink.SubjectName,
                    activeLink.Caller,
                    activeLink.Audit,
                    parsed.DetectedBureau!,
                    parsed.DetectedReportDate,
                    parsed.Pages,
                    Convert.ToHexString(SHA256.HashData(pdfBytes))
                );
                var expiresAt = Keep(DraftKey(draftToken), draft);
                _cache.Remove(LinkKey(token));
                return new CreditReportPreview(
                    draftToken,
                    draft.Bureau,
                    draft.ReportDate,
                    draft.Pages,
                    CreditReportPdfParser.ExtractSections(draft.Pages),
                    expiresAt,
                    draft.SubjectName
                );
            }
            finally
            {
                activeLink.Gate.Release();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pdfBytes);
        }
    }

    /// <summary>Persists a reviewed draft, or returns the existing report when the content is a duplicate.</summary>
    /// <param name="draftToken">The short-lived draft token.</param>
    /// <param name="bureau">The bureau confirmed by the user.</param>
    /// <param name="reportDate">The as-of date confirmed by the user.</param>
    /// <param name="reviewedPages">The page text reviewed and optionally edited by the user.</param>
    /// <param name="browserPersonId">The person the confirming browser is signed in as.</param>
    /// <returns>The saved report identifier and whether it was a duplicate.</returns>
    /// <exception cref="CreditReportImportException">When the draft is missing, expired, or invalid.</exception>
    public async Task<CreditReportImportCompletion> ConfirmAsync(
        string? draftToken,
        string? bureau,
        DateOnly? reportDate,
        IReadOnlyList<string>? reviewedPages,
        Guid? browserPersonId
    )
    {
        var token = NormalizeToken(draftToken);
        var activeDraft = ReadLive<ReviewDraft>(DraftKey(token)) ?? throw ExpiredDraft();
        RequireRequester(activeDraft.Caller, browserPersonId);
        await activeDraft.Gate.WaitAsync();
        try
        {
            if (ReadLive<ReviewDraft>(DraftKey(token)) is null)
                throw ExpiredDraft();

            string canonicalBureau;
            try
            {
                canonicalBureau = CreditReportBureaus.Normalize(bureau ?? "");
            }
            catch (ArgumentException)
            {
                throw new CreditReportImportException(
                    "Choose Equifax, Experian, or TransUnion before confirming the report."
                );
            }
            if (reportDate is not { } asOf || asOf > _clock.Today())
                throw new CreditReportImportException(
                    "Enter the report's as-of date, which must not be in the future. Check the report itself; the upload date is not a substitute."
                );
            if (reviewedPages is null || reviewedPages.Count != activeDraft.Pages.Count)
                throw new CreditReportImportException(
                    $"Review all {activeDraft.Pages.Count} extracted pages before confirming. Return to the review page and try again."
                );
            var sanitizedPages = reviewedPages.Select(CreditReportPdfParser.RedactText).ToArray();
            var totalCharacters = sanitizedPages.Sum(page => page.Length);
            if (totalCharacters > CreditReportPdfParser.MaximumTextCharacters)
                throw new CreditReportImportException(
                    $"The reviewed text exceeds {CreditReportPdfParser.MaximumTextCharacters:N0} characters. Shorten the edits and try again."
                );
            if (sanitizedPages.All(string.IsNullOrWhiteSpace))
                throw new CreditReportImportException(
                    "The reviewed report contains no text. Keep at least one report detail or discard the draft."
                );

            if (
                activeDraft.Caller.PersonId is not { } callerId
                || !await _access.CanManageAsync(callerId, activeDraft.SubjectId)
            )
                throw new CreditReportImportException(
                    "The person who started this import is no longer authorized to manage the report. Ask an active guardian or the person to start a new import."
                );

            var pagesJson = JsonSerializer.Serialize(sanitizedPages);
            var sectionsJson = JsonSerializer.Serialize(
                CreditReportPdfParser.ExtractSections(sanitizedPages)
            );
            var contentHash = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes($"{canonicalBureau}\n{asOf:yyyy-MM-dd}\n{pagesJson}")
                )
            );
            await using var db = await _financeFactory.CreateDbContextAsync();
            await using var transaction = await LiabilityLedger.BeginSubjectWriteAsync(
                db,
                activeDraft.SubjectId
            );
            await _liabilities.IndexOlderReportsAsync(db, activeDraft.SubjectId);
            var existing = await db
                .CreditReports.AsNoTracking()
                .FirstOrDefaultAsync(report =>
                    report.SubjectId == activeDraft.SubjectId && report.ContentHash == contentHash
                );
            var duplicate = existing is not null;
            var report = existing;
            if (report is null)
            {
                report = new CreditReport
                {
                    SubjectId = activeDraft.SubjectId,
                    Bureau = canonicalBureau,
                    ReportDate = asOf,
                    PageCount = sanitizedPages.Length,
                    ContentHash = contentHash,
                    SourcePdfSha256 = activeDraft.SourcePdfSha256,
                    ExtractedPages = pagesJson,
                    StructuredSections = sectionsJson,
                };
                db.CreditReports.Add(report);
                await _liabilities.AddReportAsync(db, report);
                db.ChangeLog.Add(
                    new FinanceChangeLogEntry
                    {
                        Action = "import",
                        Kind = "credit_report",
                        RecordId = report.Id,
                        SubjectId = activeDraft.SubjectId,
                        After = JsonSerializer.Serialize(
                            new
                            {
                                report.Bureau,
                                reportDate = asOf,
                                report.PageCount,
                            }
                        ),
                        Actor = activeDraft.Caller.Login,
                        Origin = activeDraft.Audit.Origin,
                        RequestId = activeDraft.Audit.RequestId,
                    }
                );
                try
                {
                    await db.SaveChangesAsync();
                }
                catch (DbUpdateException exception)
                    when (exception.InnerException
                            is PostgresException
                            {
                                SqlState: PostgresErrorCodes.UniqueViolation,
                                ConstraintName: "IX_credit_report_subject_id_content_hash",
                            }
                    )
                {
                    await using var duplicateDb = await _financeFactory.CreateDbContextAsync();
                    report = await duplicateDb
                        .CreditReports.AsNoTracking()
                        .FirstOrDefaultAsync(item =>
                            item.SubjectId == activeDraft.SubjectId
                            && item.ContentHash == contentHash
                        );
                    if (report is null)
                        throw;
                    duplicate = true;
                }
            }

            await transaction.CommitAsync();
            await _access.LogAsync(
                activeDraft.Caller,
                activeDraft.SubjectId,
                "confirm_credit_report_import",
                "allowed",
                1
            );
            _cache.Remove(DraftKey(token));
            return new CreditReportImportCompletion(report.Id, duplicate);
        }
        finally
        {
            activeDraft.Gate.Release();
        }
    }

    /// <summary>Deletes an imported report and its liability observations for an authorized person.</summary>
    /// <param name="person">The person's name or <c>me</c>.</param>
    /// <param name="reportId">The report identifier returned by <c>list_credit_reports</c>.</param>
    /// <returns>The name of the person whose report was deleted.</returns>
    /// <exception cref="CreditReportImportException">When the report id is invalid, missing, or the caller cannot manage the report.</exception>
    public async Task<string> DeleteAsync(string? person, string? reportId)
    {
        var (subject, caller) = await _access.ResolveAsync(person, "delete_credit_report");
        if (
            caller.PersonId is not { } callerId
            || !await _access.CanManageAsync(callerId, subject.Id)
        )
        {
            await _access.LogAsync(caller, subject.Id, "delete_credit_report", "denied", 0);
            throw new CreditReportImportException(
                "Only the person or their active guardian can delete this credit report."
            );
        }

        if (!Guid.TryParse(reportId, out var id))
            throw new CreditReportImportException(
                "reportId must be an id returned by list_credit_reports."
            );
        await using var db = await _financeFactory.CreateDbContextAsync();
        await using var transaction = await LiabilityLedger.BeginSubjectWriteAsync(db, subject.Id);
        var report = await db.CreditReports.FirstOrDefaultAsync(item =>
            item.Id == id && item.SubjectId == subject.Id
        );
        if (report is null)
            throw new CreditReportImportException(
                "That report was not found for this person. Use list_credit_reports to choose a report id."
            );
        await RemoveReportAsync(db, report, caller.Login, default);
        await transaction.CommitAsync();
        await _access.LogAsync(caller, subject.Id, "delete_credit_report", "allowed", 1);
        return subject.Name;
    }

    /// <summary>Describes one exact credit report that the signed-in account may delete.</summary>
    /// <param name="core">The current Core context.</param>
    /// <param name="owner">The server-validated account that will own the proposal.</param>
    /// <param name="reportId">A report identifier from <c>list_credit_reports</c>.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>The report's identity and effect. No extracted contents are returned.</returns>
    /// <exception cref="CreditReportImportException">The report is absent or the account lacks authority.</exception>
    public async Task<string> DescribeDeletionAsync(
        CoreDbContext core,
        PersonAccount owner,
        Guid reportId,
        CancellationToken ct
    )
    {
        await using var db = await _financeFactory.CreateDbContextAsync(ct);
        var (report, managed) = await FindReportAsync(db, core, owner, reportId, ct);
        // Preparation rolls back when it refuses, so the denial is logged outside its transaction.
        if (report is not null && !managed)
            await _access.LogAsync(
                new Caller(owner.Login, owner.PersonId, null),
                report.SubjectId,
                "delete_credit_report",
                "denied",
                0
            );
        if (report is null || !managed)
            throw new CreditReportImportException(
                "That report is unavailable for deletion. Choose a report from list_credit_reports for yourself or a child you actively guard."
            );
        var name = await core
            .DataSubjects.Where(person => person.Id == report.SubjectId)
            .Select(person => person.DisplayName)
            .SingleAsync(ct);
        return $"Permanently delete {name}'s {report.Bureau} credit report dated {report.ReportDate:yyyy-MM-dd} (report ID {report.Id}). The extracted text and liability observations from this report will be removed. Other reports will stay saved.";
    }

    /// <summary>Deletes the authorized report in the same transaction as the confirmation receipt.</summary>
    /// <param name="core">The Core context with the active confirmation transaction.</param>
    /// <param name="owner">The server-validated account that owns the proposal.</param>
    /// <param name="reportId">The exact report identifier from the proposal.</param>
    /// <param name="ct">Request cancellation.</param>
    /// <returns>Whether the authorized report still existed and was deleted.</returns>
    /// <exception cref="InvalidOperationException">The confirmation transaction is missing.</exception>
    public async Task<bool> DeleteConfirmedAsync(
        CoreDbContext core,
        PersonAccount owner,
        Guid reportId,
        CancellationToken ct
    )
    {
        var transaction = core.Database.CurrentTransaction
            ?? throw new InvalidOperationException(
                "Credit-report deletion requires an active confirmation transaction. Prepare and confirm a fresh proposal."
            );
        await using var db = await _financeFactory.CreateDbContextAsync(ct);
        db.Database.SetDbConnection(core.Database.GetDbConnection(), contextOwnsConnection: false);
        await db.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct);

        var (report, managed) = await FindReportAsync(db, core, owner, reportId, ct);
        if (report is null)
            return false;
        if (managed)
        {
            await LiabilityLedger.LockSubjectAsync(db, report.SubjectId, ct);
            (report, managed) = await FindReportAsync(db, core, owner, reportId, ct);
            if (report is null)
                return false;
        }
        if (managed)
            await RemoveReportAsync(db, report, owner.Login, ct);
        // Saved with the confirmation receipt, for a refusal as much as for a deletion.
        await AccessService.LogAsync(
            core,
            new Caller(owner.Login, owner.PersonId, null),
            report.SubjectId,
            "delete_credit_report",
            managed ? "allowed" : "denied",
            managed ? 1 : 0
        );
        return managed;
    }

    private static async Task<(CreditReport? Report, bool Managed)> FindReportAsync(
        FinanceDbContext db,
        CoreDbContext core,
        PersonAccount owner,
        Guid reportId,
        CancellationToken ct
    )
    {
        var report = await db
            .CreditReports.AsNoTracking()
            .SingleOrDefaultAsync(
                row => row.Id == reportId,
                ct
            );
        return (
            report,
            report is not null
                && await AccessService.CanManageAsync(core, owner.PersonId, report.SubjectId)
        );
    }

    private static async Task RemoveReportAsync(
        FinanceDbContext db,
        CreditReport report,
        string actor,
        CancellationToken ct
    )
    {
        var audit = AuditContext.Current;
        db.ChangeLog.Add(
            new FinanceChangeLogEntry
            {
                Action = "delete",
                Kind = "credit_report",
                RecordId = report.Id,
                SubjectId = report.SubjectId,
                Before = JsonSerializer.Serialize(
                    new
                    {
                        report.Bureau,
                        reportDate = report.ReportDate,
                        report.PageCount,
                    }
                ),
                Actor = actor,
                Origin = audit.Origin,
                RequestId = audit.RequestId,
            }
        );
        db.CreditReports.Remove(report);
        await db.SaveChangesAsync(ct);
        await db
            .Liabilities.Where(liability =>
                liability.SubjectId == report.SubjectId
                && !db.LiabilityObservations.Any(row => row.LiabilityId == liability.Id)
            )
            .ExecuteDeleteAsync(ct);
    }

    private static string NormalizeToken(string? token)
    {
        if (
            string.IsNullOrWhiteSpace(token)
            || token.Length > 100
            || token.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')
            )
        )
            throw new CreditReportImportException(
                "The import link is invalid. Ask your assistant for a new link."
            );
        return token;
    }

    private static string NewToken() =>
        Convert
            .ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static string LinkKey(string token) => "credit-report:link:" + token;

    private static string DraftKey(string token) => "credit-report:draft:" + token;

    private sealed class UploadLink(
        Guid subjectId,
        string subjectName,
        Caller caller,
        AuditContext.Identity audit
    )
    {
        public Guid SubjectId { get; } = subjectId;
        public string SubjectName { get; } = subjectName;
        public Caller Caller { get; } = caller;
        public AuditContext.Identity Audit { get; } = audit;
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    private sealed class ReviewDraft(
        Guid subjectId,
        string subjectName,
        Caller caller,
        AuditContext.Identity audit,
        string bureau,
        DateOnly? reportDate,
        IReadOnlyList<string> pages,
        string sourcePdfSha256
    )
    {
        public Guid SubjectId { get; } = subjectId;
        public string SubjectName { get; } = subjectName;
        public Caller Caller { get; } = caller;
        public AuditContext.Identity Audit { get; } = audit;
        public string Bureau { get; } = bureau;
        public DateOnly? ReportDate { get; } = reportDate;
        public IReadOnlyList<string> Pages { get; } = pages;
        public string SourcePdfSha256 { get; } = sourcePdfSha256;
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }
}
