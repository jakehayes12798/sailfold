using Sailfold.Lens.Health.Services;

namespace Sailfold.Gateway;

internal static class HealthConnectEndpoint
{
    internal static Task<IResult> ImportAsync(HttpContext http, HealthConnectImporter importer) =>
        PhoneUpload.ImportAsync<HealthConnectBatch>(
            http,
            PhoneUpload.Noun(HealthConnectImporter.ImportName)!,
            HealthConnectImporter.MaximumBytes,
            async (session, batch, ct) =>
            {
                var result = await importer.ImportAsync(session.PersonId, batch, ct);
                return new HealthConnectReceipt(result.IngestRunId, result.Added, result.Updated, result.Skipped, 0);
            }
        );
}
