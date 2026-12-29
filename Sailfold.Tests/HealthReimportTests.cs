using System.Text;
using Sailfold.Data;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>
/// Running stored XML documents through the importer again. Its own class, so its document folder holds only this test's file
/// and the counts are exact. Synthetic content only.
/// </summary>
public sealed class HealthReimportTests(DbFixture fx) : IClassFixture<DbFixture>
{
    [DbFact]
    public async Task Reimporting_stored_xml_adds_nothing_twice_and_leaves_out_a_missing_file()
    {
        var owner = fx.NewPerson();
        var provider = new Provider
        {
            Name = "CcdaProv-" + Guid.NewGuid().ToString("N")[..8],
            DefaultSensitivity = Sensitivity.Standard,
        };
        await using (var db = fx.Health())
        {
            db.Providers.Add(provider);
            await db.SaveChangesAsync();
        }
        var xml =
            "<?xml version=\"1.0\"?><ClinicalDocument xmlns=\"urn:hl7-org:v3\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
            + "<component><structuredBody><component><section><code code=\"11450-4\"/><entry><act><statusCode code=\"active\"/>"
            + $"<entryRelationship><observation><id root=\"1.2.3\" extension=\"{Guid.NewGuid():N}\"/>"
            + "<value xsi:type=\"CD\" code=\"I10\" codeSystem=\"2.16.840.1.113883.6.90\" displayName=\"Hypertension\"/>"
            + "</observation></entryRelationship></act></entry></section></component></structuredBody></component></ClinicalDocument>";
        var importer = fx.Get<HealthImporter>();
        var first = await importer.StageAndImportAsync(owner.Id, provider, "reimport-source.xml", Encoding.UTF8.GetBytes(xml));
        Assert.True(first.Added > 0);
        var stored = await ResourceCountAsync(owner.Id);

        Assert.Equal((1, 0, 0), await importer.ReimportStoredXmlAsync());
        Assert.Equal(stored, await ResourceCountAsync(owner.Id));

        await using (var db = fx.Health())
        {
            var document = await db.SourceDocuments.AsNoTracking().SingleAsync(d => d.SubjectId == owner.Id);
            File.Delete(Sailfold.Core.Import.DocumentFiles.ResolveStoredPath(fx.DocumentRoot, document.StoragePath));
        }
        Assert.Equal((0, 0, 0), await importer.ReimportStoredXmlAsync());
    }

    [DbFact]
    public async Task Staging_treats_its_file_as_temporary()
    {
        var importer = new HealthImporter(
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<IDbContextFactory<Sailfold.Data.CoreDbContext>>(),
            fx.DocumentRoot
        )
        {
            WriteStagedAsync = async (path, content) =>
            {
                await File.WriteAllBytesAsync(path, content[..1]);
                throw new IOException("Synthetic write failure.");
            },
        };
        var name = $"partial-{Guid.NewGuid():N}.xml";

        await Assert.ThrowsAsync<IOException>(() =>
            importer.StageAndImportAsync(Guid.NewGuid(), new Provider { Name = "Synthetic" }, name, [1, 2])
        );

        Assert.False(File.Exists(Path.Combine(fx.DocumentRoot, "Pending", name)));
    }

    private async Task<int> ResourceCountAsync(Guid subject)
    {
        await using var db = fx.Health();
        return await db.Resources.CountAsync(r => r.SubjectId == subject);
    }
}
