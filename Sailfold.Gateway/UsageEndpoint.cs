using Sailfold.Lens.Wellness.Services;

namespace Sailfold.Gateway;

/// <summary>Accepts a phone's app usage upload (ADR-0021).</summary>
internal static class UsageEndpoint
{
    /// <summary>Stores one upload for the person signed in on the phone.</summary>
    /// <param name="http">The request.</param>
    /// <param name="importer">The usage importer.</param>
    /// <returns>The day counts, or an error reply.</returns>
    internal static Task<IResult> ImportAsync(HttpContext http, UsageImporter importer) =>
        PhoneUpload.ImportAsync<UsageBatch>(
            http,
            PhoneUpload.Noun(UsageImporter.ImportName)!,
            UsageImporter.MaximumBytes,
            async (session, batch, ct) =>
            {
                var result = await importer.ImportAsync(session.PersonId, batch, ct);
                return new UsageReceipt(result.Added, result.Updated, result.Skipped, 0);
            }
        );
}
