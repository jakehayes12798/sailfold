using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sailfold.Core.Tools;
using Sailfold.Data;

namespace Sailfold.Gateway;

internal static class LocationEndpoint
{
    internal const string Limit = "household-location-report";
    internal const int MaxRequestBytes = 2048;
    internal sealed record Receipt(bool Accepted);

    internal static Task<IResult> ReportAsync(
        HttpContext http, IDbContextFactory<CoreDbContext> factory, TimeProvider clock, ILoggerFactory logs) =>
        PhoneUpload.ImportAsync<LocationReport>(http, "Household Location", MaxRequestBytes,
            async (session, report, ct) =>
            {
                if (http.Request.Headers["Sailfold-Platform"] != "android")
                    throw new UnauthorizedAccessException("Location collection requires a registered Android device. Open Household Location on Android.");
                try
                {
                    await using var db = await factory.CreateDbContextAsync(ct);
                    return new Receipt(await new HouseholdLocationService(db, clock).ReportAsync(session, report, ct));
                }
                catch (ArgumentException ex) when (ToolErrors.IsCallerFacing(ex))
                {
                    throw new ToolException(ex.Message);
                }
                catch (NpgsqlException ex)
                {
                    // Database errors can quote rejected parameter values. Keep a diagnostic without the request data.
                    logs.CreateLogger(nameof(LocationEndpoint)).LogError(
                        "Location report storage failed with PostgreSQL status {SqlState} in request {RequestId}",
                        ex.SqlState, http.TraceIdentifier);
                    throw new ToolException("The home server could not store the location report. Refresh Household Location and ask the server operator to check PostgreSQL if this continues.");
                }
            });
}
