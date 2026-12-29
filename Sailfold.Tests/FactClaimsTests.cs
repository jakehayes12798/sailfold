using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Lens.Pets.Tools;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Database integration checks for shared sourced claims and resolution.</summary>
public class FactClaimsTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    /// <summary>Provider disagreements are retained, exact replays are no-ops, and a chosen claim becomes effective.</summary>
    [DbFact]
    public async Task CompetingClaimsAreRetainedAndResolvable()
    {
        var person = fixture.NewPerson("ClaimSubject");
        await using var db = fixture.Core();
        var original = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|loinc|1234|2026-01-01",
            "{\"value\":\"present\"}",
            "portal",
            "portal:synthetic-a"
        );
        var replay = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|loinc|1234|2026-01-01",
            "{\"value\":\"present\"}",
            "portal",
            "portal:synthetic-a"
        );
        var competing = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|loinc|1234|2026-01-01",
            "{\"value\":\"absent\"}",
            "document",
            "document:synthetic-b"
        );

        Assert.Equal(original.Claim.Id, replay.Claim.Id);
        Assert.Null(replay.Conflict);
        Assert.NotNull(competing.Conflict);
        Assert.True(original.Claim.IsEffective);
        Assert.False(competing.Claim.IsEffective);

        await FactClaims.ResolveAsync(db, competing.Conflict!.Id, competing.Claim.Id, person.Id);
        Assert.True(
            await db
                .FactClaims.Where(c => c.SubjectId == person.Id && c.IsEffective)
                .AnyAsync(c => c.Id == competing.Claim.Id)
        );
        Assert.NotNull(
            await db
                .FactConflicts.Where(c => c.Id == competing.Conflict.Id)
                .Select(c => c.ResolvedAt)
                .SingleAsync()
        );
    }

    /// <summary>Resolving a backfilled conflict activates the selected formerly superseded claim.</summary>
    [DbFact]
    public async Task ResolvingBackfilledConflictActivatesTheSelectedClaim()
    {
        var person = fixture.NewPerson("ClaimBackfillResolution");
        await using var db = fixture.Core();
        var original = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic-backfill-resolution",
            "{\"value\":\"present\"}",
            "portal",
            "portal:synthetic-backfill-a"
        );
        var competing = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic-backfill-resolution",
            "{\"value\":\"absent\"}",
            "document",
            "document:synthetic-backfill-b"
        );
        competing.Claim.ClaimStatus = "superseded";
        await db.SaveChangesAsync();

        await FactClaims.ResolveAsync(db, competing.Conflict!.Id, competing.Claim.Id, person.Id);

        var selected = await db.FactClaims.SingleAsync(c => c.Id == competing.Claim.Id);
        Assert.True(selected.IsEffective);
        Assert.Equal("active", selected.ClaimStatus);
        Assert.False((await db.FactClaims.SingleAsync(c => c.Id == original.Claim.Id)).IsEffective);
    }

    /// <summary>Replaying an unresolved competing assertion returns its existing claim and conflict.</summary>
    [DbFact]
    public async Task ReplayingAnUnresolvedCompetingClaimIsIdempotent()
    {
        var person = fixture.NewPerson("ClaimConflictReplay");
        await using var db = fixture.Core();
        var original = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic-conflict-replay",
            "{\"value\":\"present\"}",
            "portal",
            "portal:synthetic-original"
        );
        var competing = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic-conflict-replay",
            "{\"value\":\"absent\"}",
            "document",
            "document:synthetic-competing"
        );
        var replay = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic-conflict-replay",
            "{\"value\":\"absent\"}",
            "document",
            "document:synthetic-competing"
        );

        Assert.NotNull(competing.Conflict);
        Assert.Equal(competing.Claim.Id, replay.Claim.Id);
        Assert.Equal(competing.Conflict.Id, replay.Conflict?.Id);
        Assert.Equal(2, await db.FactClaims.CountAsync(c => c.SubjectId == person.Id));
        Assert.Equal(
            1,
            await db.FactConflicts.CountAsync(c => c.SubjectId == person.Id && c.ResolvedAt == null)
        );
        Assert.True(original.Claim.IsEffective);
    }

    /// <summary>A newer assertion from a source supersedes its older unresolved conflict replay candidate.</summary>
    [DbFact]
    public async Task A_stale_competing_claim_does_not_mask_a_later_same_source_assertion()
    {
        var person = fixture.NewPerson("ClaimLatestSourceAssertion");
        await using var db = fixture.Core();
        var assertedAt = DateTimeOffset.UtcNow;
        const string key = "account|synthetic-latest-source";
        await FactClaims.AssertAsync(
            db,
            person.Id,
            "finance",
            key,
            "{\"balance\":100}",
            "portal",
            "portal:synthetic-a",
            assertedAt: assertedAt
        );
        var competing = await FactClaims.AssertAsync(
            db,
            person.Id,
            "finance",
            key,
            "{\"balance\":80}",
            "portal",
            "portal:synthetic-b",
            assertedAt: assertedAt.AddSeconds(1)
        );
        var matching = await FactClaims.AssertAsync(
            db,
            person.Id,
            "finance",
            key,
            "{\"balance\":100}",
            "portal",
            "portal:synthetic-b",
            assertedAt: assertedAt.AddSeconds(2)
        );
        Assert.True(matching.Claim.IsEffective);
        var changedAgain = await FactClaims.AssertAsync(
            db,
            person.Id,
            "finance",
            key,
            "{\"balance\":80}",
            "portal",
            "portal:synthetic-b",
            assertedAt: assertedAt.AddSeconds(3)
        );

        Assert.NotNull(competing.Conflict);
        Assert.NotEqual(competing.Claim.Id, changedAgain.Claim.Id);
        Assert.True(changedAgain.Claim.IsEffective);
        Assert.Equal(
            changedAgain.Claim.Id,
            await db
                .FactClaims.Where(c => c.SubjectId == person.Id && c.IsEffective)
                .Select(c => c.Id)
                .SingleAsync()
        );
    }

    /// <summary>JSONB formatting differences from another source do not create a false conflict.</summary>
    [DbFact]
    public async Task EquivalentJsonValuesFromDifferentSourcesDoNotConflict()
    {
        var person = fixture.NewPerson("ClaimJsonEquality");
        await using var db = fixture.Core();
        await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic-json-equality",
            "{\"value\": \"present\", \"detail\": {\"code\": 7}}",
            "portal",
            "portal:synthetic-json-a"
        );
        var equivalent = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic-json-equality",
            "{\"detail\":{\"code\":7},\"value\":\"present\"}",
            "document",
            "document:synthetic-json-b"
        );

        Assert.Null(equivalent.Conflict);
        Assert.True(equivalent.Claim.IsEffective);
        Assert.Equal(2, await db.FactClaims.CountAsync(c => c.SubjectId == person.Id));
        Assert.Empty(await db.FactConflicts.Where(c => c.SubjectId == person.Id).ToListAsync());
    }

    /// <summary>Health claims with matching clinical content ignore provider and reporter metadata.</summary>
    [DbFact]
    public async Task EquivalentHealthClaimsIgnoreSourceSpecificFhirMetadata()
    {
        var person = fixture.NewPerson("HealthClaimMetadata");
        await using var db = fixture.Core();
        var selfReported = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|loinc|synthetic-code|2026-01-10",
            """
            {"resourceType":"Condition","id":"self-report-id","subject":{"reference":"Patient/self"},"asserter":{"reference":"Patient/reporter-a"},"recordedDate":"2026-01-10T00:00:00Z","code":{"text":"Synthetic condition"},"clinicalStatus":{"text":"active"}}
            """,
            "user",
            "user:synthetic-health-report",
            claimType: "self_reported"
        );
        var imported = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|loinc|synthetic-code|2026-01-10",
            """
            {"resourceType":"Condition","id":"portal-resource-id","subject":{"reference":"Patient/portal"},"asserter":{"reference":"Organization/provider"},"recordedDate":"2026-01-11T00:00:00Z","code":{"text":"Synthetic condition"},"clinicalStatus":{"text":"active"}}
            """,
            "portal",
            "portal:synthetic-health-import"
        );

        Assert.Null(imported.Conflict);
        Assert.True(selfReported.Claim.IsEffective);
        Assert.False(imported.Claim.IsEffective);
        Assert.Empty(await db.FactConflicts.Where(c => c.SubjectId == person.Id).ToListAsync());
    }

    /// <summary>Rejects malformed claim values and unsupported source types with actionable validation messages.</summary>
    [DbFact]
    public async Task RejectsMalformedClaimValueAndSourceType()
    {
        var person = fixture.NewPerson("ClaimValidation");
        await using var db = fixture.Core();
        var valueError = await Assert.ThrowsAsync<ArgumentException>(() =>
            FactClaims.AssertAsync(
                db,
                person.Id,
                "health",
                "fact",
                "not-json",
                "portal",
                "synthetic"
            )
        );
        var sourceError = await Assert.ThrowsAsync<ArgumentException>(() =>
            FactClaims.AssertAsync(
                db,
                person.Id,
                "health",
                "fact",
                "{}",
                "unknown",
                "synthetic"
            )
        );
        Assert.Contains("valid JSON", valueError.Message);
        Assert.Contains("portal, document, or user", sourceError.Message);
    }

    /// <summary>Stopping and later reasserting the same user claim creates a fresh effective assertion.</summary>
    [DbFact]
    public async Task StoppedSelfReportCanBeReasserted()
    {
        var person = fixture.NewPerson("ClaimReactivation");
        await using var db = fixture.Core();
        var first = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic",
            "{\"value\":\"present\"}",
            "user",
            "user:synthetic",
            claimType: "self_reported"
        );
        await FactClaims.StopSelfReportAsync(db, first.Claim.Id, person.Id);
        var reasserted = await FactClaims.AssertAsync(
            db,
            person.Id,
            "health",
            "Condition|synthetic",
            "{\"value\":\"present\"}",
            "user",
            "user:synthetic",
            claimType: "self_reported"
        );

        Assert.NotEqual(first.Claim.Id, reasserted.Claim.Id);
        Assert.True(reasserted.Claim.IsEffective);
        Assert.Equal("active", reasserted.Claim.ClaimStatus);
        Assert.Null(reasserted.Conflict);
    }

    /// <summary>Household-entered pet facts receive a user source claim with an assertion timestamp.</summary>
    [DbFact]
    public async Task PetToolWritesSharedUserProvenance()
    {
        var tools = fixture.Get<PetsTools>();
        var pet = JsonDocument.Parse(
            await tools.AddPet($"Synthetic Pet {Guid.NewGuid():N}", "Cat")
        );
        var subjectId = pet.RootElement.GetProperty("Id").GetGuid();
        using var db = fixture.Core();
        var claim = await db.FactClaims.SingleAsync(c =>
            c.SubjectId == subjectId && c.Lens == "pets" && c.FactKey == $"profile:{subjectId:N}"
        );

        Assert.Equal("user", claim.SourceKind);
        Assert.NotEqual(default, claim.AssertedAt);
        Assert.True(claim.IsEffective);
    }

    /// <summary>A failure while closing the conflict leaves no half-recorded correction behind.</summary>
    [DbFact]
    public async Task A_correction_that_cannot_close_its_conflict_records_nothing()
    {
        var person = fixture.NewPerson("ClaimAtomicCorrection");
        Guid conflictId;
        int claimsBefore;
        await using (var db = fixture.Core())
        {
            await FactClaims.AssertAsync(
                db,
                person.Id,
                "health",
                "Condition|synthetic-atomic",
                "{\"value\":\"present\"}",
                "portal",
                "portal:synthetic-atomic-a"
            );
            var competing = await FactClaims.AssertAsync(
                db,
                person.Id,
                "health",
                "Condition|synthetic-atomic",
                "{\"value\":\"absent\"}",
                "document",
                "document:synthetic-atomic-b"
            );
            conflictId = competing.Conflict!.Id;
            claimsBefore = await db.FactClaims.CountAsync(c => c.SubjectId == person.Id);
        }

        var options = new DbContextOptionsBuilder<CoreDbContext>(
            fixture.Get<DbContextOptions<CoreDbContext>>()
        )
            .AddInterceptors(new FailWhenConflictCloses())
            .Options;
        await using (var db = new CoreDbContext(options))
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                FactClaims.ResolveWithCorrectionAsync(
                    db,
                    conflictId,
                    "{\"value\":\"resolved\"}",
                    person.Id
                )
            );

        await using var verify = fixture.Core();
        Assert.Equal(claimsBefore, await verify.FactClaims.CountAsync(c => c.SubjectId == person.Id));
        Assert.Null((await verify.FactConflicts.SingleAsync(c => c.Id == conflictId)).ResolvedAt);
    }

    private sealed class FailWhenConflictCloses : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        ) =>
            eventData.Context!.ChangeTracker.Entries<FactConflict>()
                .Any(e => e.State == EntityState.Modified)
                ? throw new InvalidOperationException("Synthetic save failure.")
                : ValueTask.FromResult(result);
    }
}
