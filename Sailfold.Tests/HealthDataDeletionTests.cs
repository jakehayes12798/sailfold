using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Health;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Health.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>Deleting a person's Health Lens data: isolation, authority, atomicity, re-running and stored files. All data is synthetic.</summary>
public sealed class HealthDataDeletionTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private const string Marker = "SyntheticSecretContent";

    private sealed class Store : IRefreshTokenStore
    {
        public List<string> Deleted { get; } = [];
        public List<string> Overwritten { get; } = [];
        public Action? OnDelete { get; set; }

        public Task<string> CreateAsync(string name, string value, CancellationToken ct) =>
            Task.FromResult(Guid.NewGuid().ToString());

        public Task<string> ReadAsync(string secretId, CancellationToken ct) => Task.FromResult("");

        public Task WriteAsync(string secretId, string value, CancellationToken ct)
        {
            Overwritten.Add(secretId);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string secretId, CancellationToken ct)
        {
            OnDelete?.Invoke();
            Deleted.Add(secretId);
            return Task.CompletedTask;
        }
    }

    private sealed record Seeded(
        Guid Id,
        string Login,
        string Name,
        string SecretId,
        Guid OwnProvider,
        List<string> Files
    );

    private readonly Store _store = new();

    private HealthDataDeletionService Service() =>
        new(
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            Path.Combine(fx.DocumentRoot, "attachments"),
            fx.Get<AccessService>(),
            fx.DocumentRoot,
            _store,
            new HealthSyncGate("Global\\Sailfold.Tests." + Guid.NewGuid().ToString("N"))
        );

    /// <summary>Gives a new person one row in every place deletion touches, including a real encrypted file and a plain import copy.</summary>
    private async Task<Seeded> SeedAsync(Guid sharedProvider)
    {
        var person = fx.NewPerson("Del");
        var friend = fx.NewPerson("Friend");
        using var scope = DbFixture.As(person.Login);
        var files = new List<string>();
        var own = fx.NewHealthProvider(Marker);
        var shared = sharedProvider;
        await using var health = fx.Health();
        health.Providers.Add(own);
        await health.SaveChangesAsync();

        foreach (var encrypted in new[] { true, false })
        {
            var importer = new HealthImporter(
                fx.Get<IDbContextFactory<HealthDbContext>>(),
                fx.Get<IDbContextFactory<CoreDbContext>>(),
                fx.DocumentRoot,
                encrypted
                    ? new DocumentFiles(RandomNumberGenerator.GetBytes(32))
                    : new DocumentFiles()
            );
            var name = $"synthetic-{Guid.NewGuid():N}.txt";
            await File.WriteAllTextAsync(
                Path.Combine(fx.DocumentRoot, "Pending", name),
                $"{Marker} {Guid.NewGuid():N}"
            );
            var provider = encrypted
                ? own
                : await health.Providers.AsNoTracking().SingleAsync(p => p.Id == shared);
            var result = await importer.ImportAsync(
                fx.HouseholdId,
                person.Id,
                provider,
                Sensitivity.Standard,
                name,
                Marker
            );
            var document = await health
                .SourceDocuments.AsNoTracking()
                .SingleAsync(d => d.Id == result.DocumentId);
            files.Add(DocumentFiles.ResolveStoredPath(fx.DocumentRoot, document.StoragePath));
            if (!encrypted)
                files.Add(
                    Assert.Single(
                        Directory.GetFiles(Path.Combine(fx.DocumentRoot, "Processed"), "*-" + name)
                    )
                );
        }

        var secret = "secret-" + Guid.NewGuid().ToString("N");
        health.HealthConnections.Add(
            new HealthConnection
            {
                HouseholdId = fx.HouseholdId,
                SubjectId = person.Id,
                ProviderId = own.Id,
                FhirBase = "https://fhir.example.test",
                PatientFhirId = Marker,
                RefreshTokenSecretId = secret,
            }
        );
        health.ChangeLog.Add(
            new HealthChangeLogEntry
            {
                Action = "update",
                Kind = "Condition",
                RecordId = Guid.NewGuid(),
                SubjectId = person.Id,
                Before = $$"""{"text":"{{Marker}}"}""",
                After = $$"""{"text":"{{Marker}}"}""",
                Actor = person.Login,
                RequestId = "synthetic",
            }
        );
        await health.SaveChangesAsync();

        await using var core = fx.Core();
        FactClaim Claim(bool effective, Guid? supersedes) =>
            new()
            {
                HouseholdId = fx.HouseholdId,
                SubjectId = person.Id,
                Lens = "health",
                FactKey = "synthetic-" + person.Id,
                Value = $$"""{"text":"{{Marker}}"}""",
                Source = "synthetic",
                IsEffective = effective,
                SupersedesId = supersedes,
            };
        var first = Claim(false, null);
        core.FactClaims.Add(first);
        await core.SaveChangesAsync();
        var second = Claim(true, first.Id);
        core.FactClaims.Add(second);
        await core.SaveChangesAsync();
        core.FactConflicts.Add(
            new FactConflict
            {
                HouseholdId = fx.HouseholdId,
                SubjectId = person.Id,
                Lens = "health",
                FactKey = first.FactKey,
                ExistingClaimId = first.Id,
                IncomingClaimId = second.Id,
            }
        );
        await core.SaveChangesAsync();
        await fx.Get<CareReminderService>()
            .EnsureAsync(
                new CareDueEvent(
                    fx.HouseholdId,
                    person.Id,
                    "health",
                    "synthetic-" + person.Id,
                    "medication",
                    Marker,
                    null
                )
            );
        var access = fx.Get<AccessService>();
        await access.CreateGrantAsync(
            await access.GetCallerAsync(),
            person.Id,
            friend.Id,
            false,
            null,
            Marker
        );
        // A photo on one of the imported records. Appended last, so Files[0] stays a document.
        var attachmentRoot = Path.Combine(fx.DocumentRoot, "attachments");
        Directory.CreateDirectory(attachmentRoot);
        var attachments = new AttachmentStore(
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            fx.Services!.GetServices<IAttachmentTargets>(),
            attachmentRoot,
            new DocumentFiles(RandomNumberGenerator.GetBytes(32))
        );
        var record = await health.Resources.AsNoTracking().FirstAsync(r => r.SubjectId == person.Id);
        var photo = await attachments.AddAsync(
            HealthAttachmentTargets.Kind,
            record.Id,
            "synthetic.jpg",
            [0xFF, 0xD8, 0xFF, .. Guid.NewGuid().ToByteArray()],
            null
        );
        var row = await core.Attachments.AsNoTracking().SingleAsync(a => a.Id == photo.Attachment.Id);
        files.Add(DocumentFiles.ResolveStoredPath(attachmentRoot, row.StoragePath));
        return new Seeded(person.Id, person.Login, person.Name, secret, own.Id, files);
    }

    private async Task<Guid> SharedProviderAsync()
    {
        await using var health = fx.Health();
        var shared = fx.NewHealthProvider("Shared");
        health.Providers.Add(shared);
        await health.SaveChangesAsync();
        return shared.Id;
    }

    private async Task<long> CountAsync(string sql, Guid subject)
    {
        await using var db = fx.Health();
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.Parameters.Add(new NpgsqlParameter("subject", subject));
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<Dictionary<string, long>> RemainingAsync(Guid subject)
    {
        var result = new Dictionary<string, long>();
        foreach (var table in HealthDataDeletionCoverage.Tables.Where(t => t.Remaining is not null))
            result[table.Table] = await CountAsync(
                $"SELECT count(*) FROM {table.Table} WHERE {table.Remaining}",
                subject
            );
        return result;
    }

    private async Task<HealthDataDeletionResult> DeleteAsync(Guid subject)
    {
        var service = Service();
        var preview = await service.PreviewAsync(subject);
        return await service.DeleteAsync(subject, preview.Code);
    }

    private Task SqlAsync(string sql)
    {
        using var db = fx.Health();
        db.Database.ExecuteSqlRaw(sql);
        return Task.CompletedTask;
    }

    /// <summary>A table in either database model that the coverage list does not name fails here.</summary>
    [Fact]
    public void Every_table_in_the_core_and_health_models_is_listed()
    {
        const string connection = "Host=localhost;Database=unused_test;Username=unused";
        using var core = new CoreDbContext(
            new DbContextOptionsBuilder<CoreDbContext>().UseNpgsql(connection).Options
        );
        using var health = new HealthDbContext(
            new DbContextOptionsBuilder<HealthDbContext>().UseNpgsql(connection).Options
        );
        var listed = HealthDataDeletionCoverage.Tables.Select(t => t.Table).ToList();

        Assert.Equal(listed.Count, listed.Distinct().Count());
        Assert.All(
            core.Model.GetEntityTypes()
                .Concat(health.Model.GetEntityTypes())
                .Select(t => $"{t.GetSchema()}.{t.GetTableName()}"),
            table => Assert.Contains(table, listed)
        );
    }

    /// <summary>Some tables are created by hand-written SQL, so the live catalog is compared as well.</summary>
    [DbFact]
    public async Task The_coverage_list_matches_the_database_catalog_exactly()
    {
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT schemaname || '.' || tablename FROM pg_tables WHERE schemaname IN ('core', 'health')",
            connection
        );
        var tables = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));

        Assert.Equal(
            tables.Order(StringComparer.Ordinal),
            HealthDataDeletionCoverage.Tables.Select(t => t.Table).Order(StringComparer.Ordinal)
        );
    }

    /// <summary>One person's data and files go, the other's stay, logs keep no content, and running again changes nothing.</summary>
    [DbFact]
    public async Task Deleting_one_person_leaves_the_other_untouched_and_can_be_run_again()
    {
        var shared = await SharedProviderAsync();
        var mine = await SeedAsync(shared);
        var other = await SeedAsync(shared);
        var otherBefore = await RemainingAsync(other.Id);
        Assert.All(await RemainingAsync(mine.Id), pair => Assert.True(pair.Value > 0, pair.Key));
        var logRows = await CountAsync(
            "SELECT count(*) FROM health.change_log WHERE \"SubjectId\" = @subject",
            mine.Id
        );
        using var scope = DbFixture.As(mine.Login);

        var result = await DeleteAsync(mine.Id);

        Assert.True(result.Complete, result.Message);
        Assert.Contains("fully deleted", result.Message);
        Assert.Contains("backups", result.Message);
        Assert.All(await RemainingAsync(mine.Id), pair => Assert.True(pair.Value == 0, pair.Key));
        Assert.All(mine.Files, file => Assert.False(File.Exists(file), file));
        Assert.Equal([mine.SecretId], _store.Overwritten);
        Assert.Equal([mine.SecretId], _store.Deleted);
        Assert.Equal(otherBefore, await RemainingAsync(other.Id));
        Assert.All(other.Files, file => Assert.True(File.Exists(file), file));
        await using (var health = fx.Health())
        {
            Assert.False(await health.Providers.AnyAsync(p => p.Id == mine.OwnProvider));
            Assert.True(await health.Providers.AnyAsync(p => p.Id == shared));
            var log = await health
                .ChangeLog.AsNoTracking()
                .Where(c => c.SubjectId == mine.Id)
                .ToListAsync();
            Assert.Equal(logRows + 1, log.Count);
            var summary = Assert.Single(log, c => c.Kind == "health_data");
            Assert.Equal(mine.Login, summary.Actor);
            Assert.DoesNotContain(Marker, summary.After);
            Assert.All(log.Where(c => c != summary), c => Assert.Null(c.Before ?? c.After));
        }
        Assert.Equal(
            1,
            await CountAsync(
                "SELECT count(*) FROM core.access_log WHERE \"SubjectId\" = @subject AND \"Tool\" = 'delete_health_data' AND \"Outcome\" = 'allowed'",
                mine.Id
            )
        );
        Assert.Equal(
            2,
            await CountAsync(
                "SELECT count(*) FROM core.grant_event WHERE \"SubjectId\" = @subject",
                mine.Id
            )
        );

        var again = await Service().DeleteAsync(mine.Id, null);

        Assert.True(again.Complete);
        Assert.False(again.Counts.Any);
        Assert.Contains("nothing is left to delete", again.Message);
        Assert.Equal(
            1,
            await CountAsync(
                "SELECT count(*) FROM health.data_deletion WHERE \"SubjectId\" = @subject",
                mine.Id
            )
        );
    }

    /// <summary>Without the code from a current preview nothing happens.</summary>
    [DbFact]
    public async Task A_missing_or_stale_preview_code_deletes_nothing()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        using var scope = DbFixture.As(mine.Login);
        var before = await RemainingAsync(mine.Id);
        var preview = await Service().PreviewAsync(mine.Id);
        Assert.Equal(before, await RemainingAsync(mine.Id));

        var missing = await Assert.ThrowsAsync<ToolException>(() =>
            Service().DeleteAsync(mine.Id, null)
        );
        Assert.Contains("fully intact", missing.Message);
        Assert.Contains("Preview again", missing.Message);

        await using (var health = fx.Health())
        {
            health.ChangeLog.Add(
                new HealthChangeLogEntry
                {
                    Action = "update",
                    Kind = "Condition",
                    SubjectId = mine.Id,
                    After = "{}",
                    RequestId = "synthetic",
                }
            );
            await health.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ToolException>(() => Service().DeleteAsync(mine.Id, preview.Code));
        Assert.True((await RemainingAsync(mine.Id))["health.resource"] > 0);
        Assert.All(mine.Files, file => Assert.True(File.Exists(file)));
    }

    /// <summary>An active guardian may delete a ward's data; a stranger, a share holder, the ward against the parent and a former guardian may not.</summary>
    [DbFact]
    public async Task Only_the_person_or_an_active_guardian_may_delete()
    {
        var child = await SeedAsync(await SharedProviderAsync());
        var parent = fx.NewPerson("Parent");
        var former = fx.NewPerson("Former");
        var stranger = fx.NewPerson("Stranger");
        var reader = fx.NewPerson("Reader");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    HouseholdId = fx.HouseholdId,
                    GuardianId = parent.Id,
                    ChildId = child.Id,
                    StartsOn = today.AddDays(-10),
                }
            );
            core.Guardianships.Add(
                new Guardianship
                {
                    HouseholdId = fx.HouseholdId,
                    GuardianId = former.Id,
                    ChildId = child.Id,
                    StartsOn = today.AddDays(-10),
                    EndsOn = today.AddDays(-1),
                }
            );
            core.AccessGrants.Add(
                new AccessGrant
                {
                    HouseholdId = fx.HouseholdId,
                    SubjectId = child.Id,
                    GranteeId = reader.Id,
                    Domain = "health",
                    IncludesSensitive = true,
                }
            );
            await core.SaveChangesAsync();
        }
        var before = await RemainingAsync(child.Id);

        foreach (
            var (login, subject) in new[]
            {
                (stranger.Login, child.Id),
                (reader.Login, child.Id),
                (former.Login, child.Id),
                (child.Login, parent.Id),
            }
        )
        {
            using var denied = DbFixture.As(login);
            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Service().PreviewAsync(subject)
            );
            Assert.Contains("guardian", error.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Service().DeleteAsync(subject, "anything")
            );
        }
        Assert.Equal(before, await RemainingAsync(child.Id));
        Assert.True(
            await CountAsync(
                "SELECT count(*) FROM core.access_log WHERE \"SubjectId\" = @subject AND \"Tool\" = 'delete_health_data' AND \"Outcome\" = 'denied'",
                child.Id
            ) >= 6
        );

        using var allowed = DbFixture.As(parent.Login);
        var result = await DeleteAsync(child.Id);
        Assert.True(result.Complete, result.Message);
        Assert.Equal(0, (await RemainingAsync(child.Id))["health.resource"]);
    }

    /// <summary>A database failure part-way, after some rows are already deleted in the transaction, leaves everything in place.</summary>
    [DbFact]
    public async Task A_failure_part_way_leaves_the_data_fully_intact()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        using var scope = DbFixture.As(mine.Login);
        var before = await RemainingAsync(mine.Id);
        var name = "synthetic_fail_" + Guid.NewGuid().ToString("N");
        // Source documents are deleted after claims, reminders, records and runs.
#pragma warning disable EF1002
        await SqlAsync(
            $"CREATE FUNCTION core.{name}() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''synthetic failure''; END'; CREATE TRIGGER {name} BEFORE DELETE ON core.source_document FOR EACH ROW WHEN (OLD.\"SubjectId\" = '{mine.Id}') EXECUTE FUNCTION core.{name}();"
        );
        try
        {
            var error = await Assert.ThrowsAsync<ToolException>(() => DeleteAsync(mine.Id));
            Assert.Contains("fully intact", error.Message);
            Assert.Contains("rolled back", error.Message);
        }
        finally
        {
            await SqlAsync(
                $"DROP TRIGGER {name} ON core.source_document; DROP FUNCTION core.{name}();"
            );
        }
#pragma warning restore EF1002
        Assert.Equal(before, await RemainingAsync(mine.Id));
        Assert.All(mine.Files, file => Assert.True(File.Exists(file)));
        Assert.Empty(_store.Deleted);
        Assert.True((await DeleteAsync(mine.Id)).Complete);
    }

    /// <summary>A stored file that cannot be removed stops the deletion before anything changes.</summary>
    [DbFact]
    public async Task A_file_that_cannot_be_removed_stops_before_anything_is_deleted()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        using var scope = DbFixture.As(mine.Login);
        var before = await RemainingAsync(mine.Id);
        File.Delete(mine.Files[0]);
        Directory.CreateDirectory(mine.Files[0]);

        var error = await Assert.ThrowsAsync<ToolException>(() => DeleteAsync(mine.Id));

        Assert.Contains("fully intact", error.Message);
        Assert.Contains("folder", error.Message);
        Assert.Equal(before, await RemainingAsync(mine.Id));
        Directory.Delete(mine.Files[0]);
    }

    /// <summary>A file or saved sign-in that fails after the commit is reported as unfinished and removed by the next call.</summary>
    [DbFact]
    public async Task A_failure_removing_files_is_reported_and_finished_by_running_again()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        using var scope = DbFixture.As(mine.Login);
        _store.OnDelete = () =>
        {
            File.Delete(mine.Files[0]);
            Directory.CreateDirectory(mine.Files[0]);
            throw new InvalidOperationException("synthetic outage");
        };

        var result = await DeleteAsync(mine.Id);

        Assert.False(result.Complete);
        Assert.Equal(2, result.FilesAwaitingRemoval);
        Assert.Contains("records are deleted", result.Message);
        Assert.Contains("NOT complete", result.Message);
        Assert.Equal(0, (await RemainingAsync(mine.Id))["health.resource"]);
        Assert.Equal(2, (await Service().PreviewAsync(mine.Id)).FilesAwaitingRemoval);

        _store.OnDelete = null;
        Directory.Delete(mine.Files[0]);
        var finished = await Service().DeleteAsync(mine.Id, null);

        Assert.True(finished.Complete, finished.Message);
        Assert.Equal([mine.SecretId], _store.Deleted);
        Assert.Equal(0, (await Service().PreviewAsync(mine.Id)).FilesAwaitingRemoval);
    }

    /// <summary>A saved sign-in that Secrets Manager no longer has does not leave the deletion unfinished.</summary>
    [DbFact]
    public async Task A_saved_sign_in_that_is_already_gone_counts_as_removed()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        using var scope = DbFixture.As(mine.Login);
        _store.OnDelete = () =>
            throw new InvalidOperationException("bws secret delete failed (exit 1): 404");

        var result = await DeleteAsync(mine.Id);

        Assert.True(result.Complete, result.Message);
        Assert.Equal(0, result.FilesAwaitingRemoval);
    }

    /// <summary>Finishing later does not remove a file that someone else has stored at the same place since.</summary>
    [DbFact]
    public async Task Finishing_later_keeps_a_file_that_is_in_use_again()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        var other = fx.NewPerson("Later");
        using var scope = DbFixture.As(mine.Login);
        string stored;
        await using (var health = fx.Health())
            stored = (
                await health.SourceDocuments.AsNoTracking().FirstAsync(d => d.SubjectId == mine.Id)
            ).StoragePath;
        var path = DocumentFiles.ResolveStoredPath(fx.DocumentRoot, stored);
        _store.OnDelete = () =>
        {
            File.Delete(path);
            Directory.CreateDirectory(path);
            throw new InvalidOperationException("synthetic outage");
        };
        Assert.False((await DeleteAsync(mine.Id)).Complete);

        Directory.Delete(path);
        await File.WriteAllTextAsync(path, "imported again");
        await using (var health = fx.Health())
        {
            health.SourceDocuments.Add(
                new SourceDocument
                {
                    HouseholdId = fx.HouseholdId,
                    SubjectId = other.Id,
                    Domain = "health",
                    FileName = "again.txt",
                    ContentType = "text/plain",
                    Sha256 = Convert.ToHexStringLower(
                        SHA256.HashData(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString()))
                    ),
                    StoragePath = stored,
                }
            );
            await health.SaveChangesAsync();
        }
        _store.OnDelete = null;

        var finished = await Service().DeleteAsync(mine.Id, null);

        Assert.True(finished.Complete, finished.Message);
        Assert.True(File.Exists(path));
    }

    /// <summary>A commit the database refuses is reported as nothing deleted, after checking.</summary>
    [DbFact]
    public async Task A_refused_commit_is_reported_as_fully_intact()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        using var scope = DbFixture.As(mine.Login);
        var before = await RemainingAsync(mine.Id);
        var name = "synthetic_commit_" + Guid.NewGuid().ToString("N");
        await SqlAsync(
            $"CREATE FUNCTION health.{name}() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''synthetic commit failure''; END'; CREATE CONSTRAINT TRIGGER {name} AFTER INSERT ON health.data_deletion DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW.\"SubjectId\" = '{mine.Id}') EXECUTE FUNCTION health.{name}();"
        );
        try
        {
            var error = await Assert.ThrowsAsync<ToolException>(() => DeleteAsync(mine.Id));
            Assert.Contains("fully intact", error.Message);
            Assert.Contains("did not commit", error.Message);
        }
        finally
        {
            await SqlAsync(
                $"DROP TRIGGER {name} ON health.data_deletion; DROP FUNCTION health.{name}();"
            );
        }
        Assert.Equal(before, await RemainingAsync(mine.Id));
        Assert.All(mine.Files, file => Assert.True(File.Exists(file)));
    }

    /// <summary>The logs stay append-only: deletes and other edits are still refused, even with the blanking switch set by hand.</summary>
    [DbFact]
    public async Task Logs_still_refuse_deletes_and_any_change_other_than_blanking()
    {
        var person = fx.NewPerson("Log");
        var id = Guid.NewGuid();
        await using (var health = fx.Health())
        {
            health.ChangeLog.Add(
                new HealthChangeLogEntry
                {
                    Id = id,
                    Action = "update",
                    Kind = "Condition",
                    SubjectId = person.Id,
                    After = "{}",
                    RequestId = "synthetic",
                }
            );
            await health.SaveChangesAsync();
        }
        foreach (
            var sql in new[]
            {
                $"UPDATE health.change_log SET \"After\" = NULL WHERE \"Id\" = '{id}'",
                $"DELETE FROM health.change_log WHERE \"Id\" = '{id}'",
                $"BEGIN; SELECT set_config('guardianeye.log_blanking', 'on', true); UPDATE health.change_log SET \"Actor\" = 'someone else', \"Before\" = NULL, \"After\" = NULL WHERE \"Id\" = '{id}'; COMMIT",
                $"BEGIN; SELECT set_config('guardianeye.log_blanking', 'on', true); DELETE FROM health.change_log WHERE \"Id\" = '{id}'; COMMIT",
            }
        )
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => SqlAsync(sql));
            Assert.Contains("append-only", error.MessageText);
        }
    }

    /// <summary>The chat tool previews without changing anything, then deletes only with the preview's code.</summary>
    [DbFact]
    public async Task The_chat_tool_previews_then_needs_confirmation_with_the_code()
    {
        var mine = await SeedAsync(await SharedProviderAsync());
        using var scope = DbFixture.As(mine.Login);
        var tools = new HealthTools(
            fx.Get<IDbContextFactory<HealthDbContext>>(),
            fx.Get<IDbContextFactory<CoreDbContext>>(),
            fx.Get<AccessService>(),
            fx.Get<HealthImporter>(),
            fx.Get<ProviderDirectory>(),
            deletion: Service()
        );
        var before = await RemainingAsync(mine.Id);

        using var preview = JsonDocument.Parse(await tools.DeleteHealthData("me"));
        Assert.False(preview.RootElement.GetProperty("deleted").GetBoolean());
        Assert.Equal(
            2,
            preview.RootElement.GetProperty("willDelete").GetProperty("documents").GetInt32()
        );
        Assert.Contains("backups", preview.RootElement.GetProperty("kept").GetString());
        Assert.DoesNotContain(Marker, preview.RootElement.GetRawText());
        Assert.Equal(before, await RemainingAsync(mine.Id));

        var error = await Assert.ThrowsAsync<McpException>(() =>
            tools.DeleteHealthData("me", confirm: true)
        );
        Assert.Contains("Nothing was deleted", error.Message);

        var result = await tools.DeleteHealthData(
            "me",
            confirm: true,
            preview.RootElement.GetProperty("previewCode").GetString()
        );
        Assert.Contains("\"complete\":true", result);
    }
}
