using Sailfold.Core;
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Lens.Finance.Services;

internal static class CreditReportFreshness
{
    internal static Task<DateOnly?> LatestDateAsync(FinanceDbContext db, Guid subjectId) =>
        db
            .CreditReports.AsNoTracking()
            .Where(report => report.SubjectId == subjectId)
            .OrderByDescending(report => report.ReportDate)
            .ThenByDescending(report => report.ImportedAt)
            .Select(report => (DateOnly?)report.ReportDate)
            .FirstOrDefaultAsync();

    internal static int AgeDays(DateOnly date, TimeProvider? clock = null) =>
        clock.Today().DayNumber - date.DayNumber;

    internal static object ReminderFor(DateOnly? latest, TimeProvider? clock = null)
    {
        if (latest is null)
            return new
            {
                due = false,
                reportDate = (string?)null,
                message = "No imported credit report is on file.",
            };

        var ageDays = AgeDays(latest.Value, clock);
        var due = ageDays >= 90;
        return new
        {
            due,
            reportDate = latest.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ageDays,
            message = due
                ? "This report is at least 90 days old. Remind the person in context to obtain an updated report from AnnualCreditReport.com and upload it."
                : "No report refresh reminder is due yet.",
        };
    }
}
