using Sailfold.Data;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Pets.Tools;
using Sailfold.Lens.SmartHome;
using Sailfold.Lens.SmartHome.Models;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Vehicles.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>
/// The cleanup script's SQL (scripts/sql/cleanup-test-data.sql, issue #323) removes machine-named test pets, people and providers, keeps real
/// ones and everything recorded about them, and keeps a provider that someone who is kept still uses. Fixtures are synthetic; the run is rolled back so the scratch database is unchanged.
/// </summary>
public sealed class CleanupTestDataSqlTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static readonly string Root = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")
    );

    private static readonly string Sql = File.ReadAllText(
        Path.Combine(Root, "scripts", "sql", "cleanup-test-data.sql")
    );

    private async Task<NpgsqlTransaction> BeginScoped(NpgsqlConnection connection)
    {
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await Execute(
            connection,
            transaction,
            "SELECT set_config('guardianeye.household_id', @p0, true)",
            fx.HouseholdId.ToString()
        );
        return transaction;
    }

    private static async Task RunCleanup(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var run = connection.CreateCommand();
        run.Transaction = transaction;
        run.CommandText = Sql;
        run.CommandTimeout = 300;
        await run.ExecuteNonQueryAsync();
    }

    private static async Task IncludeMonitorHistory(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction
    ) =>
        await Execute(
            connection,
            transaction,
            "SET LOCAL guardianeye.cleanup_monitor_events = 'on'"
        );

    /// <summary>Gives a person a mobile session and one reminder monitor event, under their own account unless another is named.</summary>
    private static async Task AddMonitorEvent(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid person,
        Guid? account = null
    ) =>
        await Execute(
            connection,
            transaction,
            """
            WITH session AS (
                INSERT INTO core.mobile_session ("Id", "HouseholdId", "PersonId", "AccountId", "SessionHash", "Platform", "Label", "LastSeen", "LoginHash")
                SELECT gen_random_uuid(), "HouseholdId", "PersonId", "Id", gen_random_uuid()::text, 'android', 'Synthetic phone', now(), decode('00', 'hex')
                FROM core.person_account WHERE "PersonId" = @p0
                RETURNING "Id", "HouseholdId", "PersonId", "AccountId")
            INSERT INTO core.monitor_event ("Version", "HouseholdId", "PersonId", "AccountId", "SessionId", "State", "Operation", "IntervalDays", "At")
            SELECT gen_random_uuid(), "HouseholdId", "PersonId", coalesce(nullif(@p1, '00000000-0000-0000-0000-000000000000'::uuid), "AccountId"), "Id", 'active', 'enable', 1, now() FROM session
            """,
            person,
            account ?? Guid.Empty
        );

    private static async Task<List<string[]>> Execute(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        params object[] values
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue("p" + i, values[i]);
        var rows = new List<string[]>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(
                Enumerable
                    .Range(0, reader.FieldCount)
                    .Select(i => reader.IsDBNull(i) ? "" : reader.GetValue(i).ToString()!)
                    .ToArray()
            );
        return rows;
    }

    /// <summary>Saves a synthetic person under the given name, with a sign-in only when one is given.</summary>
    private async Task<Guid> AddSubject(string name, string? login = null)
    {
        await using var core = fx.Core();
        var subject = new DataSubject
        {
            HouseholdId = fx.HouseholdId,
            Kind = DataSubjectKind.Person,
            DisplayName = name,
        };
        core.DataSubjects.Add(subject);
        if (login is not null)
            core.PersonAccounts.Add(
                new PersonAccount
                {
                    HouseholdId = fx.HouseholdId,
                    Login = login,
                    PersonId = subject.Id,
                }
            );
        await core.SaveChangesAsync();
        return subject.Id;
    }

    private async Task AddRecord(Guid subject, Guid provider, Guid? reporter = null)
    {
        await using var db = fx.Health();
        var id = "synthetic-" + Guid.NewGuid().ToString("N");
        db.Resources.Add(
            new HealthResource
            {
                HouseholdId = fx.HouseholdId,
                SubjectId = subject,
                ProviderId = provider,
                ReporterId = reporter,
                ResourceType = "Condition",
                ContentHash = Guid.NewGuid().ToString("N"),
                FhirId = id,
                Resource = $"{{\"resourceType\":\"Condition\",\"id\":\"{id}\"}}",
            }
        );
        await db.SaveChangesAsync();
    }

    private async Task AddConnection(Guid subject, Guid provider, string fhirBase)
    {
        await using var db = fx.Health();
        db.HealthConnections.Add(
            new HealthConnection
            {
                HouseholdId = fx.HouseholdId,
                SubjectId = subject,
                ProviderId = provider,
                FhirBase = fhirBase,
                PatientFhirId = "synthetic-patient",
                RefreshTokenSecretId = Guid.NewGuid().ToString(),
            }
        );
        await db.SaveChangesAsync();
    }

    private async Task AddBankLink(Guid subject, string itemId)
    {
        await using var db = fx.Finance();
        var item = new PlaidItem
        {
            HouseholdId = fx.HouseholdId,
            SubjectId = subject,
            ItemId = itemId,
            AccessTokenSecretId = Guid.NewGuid().ToString(),
            InstitutionName = "Synthetic bank",
        };
        db.PlaidItems.Add(item);
        db.Accounts.Add(
            new FinanceAccount
            {
                HouseholdId = fx.HouseholdId,
                SubjectId = subject,
                PlaidItemId = item.Id,
                PlaidAccountId = "synthetic-account-" + Guid.NewGuid().ToString("N"),
                Name = "Synthetic checking",
                Type = "depository",
            }
        );
        await db.SaveChangesAsync();
    }

    private async Task<Provider> AddProvider(string name)
    {
        await using var db = fx.Health();
        var provider = new Provider { HouseholdId = fx.HouseholdId, Name = name };
        db.Providers.Add(provider);
        await db.SaveChangesAsync();
        return provider;
    }

    /// <summary>
    /// Runs the cleanup in a rolled-back transaction against synthetic pets and providers: machine-named ones are removed, real ones
    /// (including a real provider that merely starts with "Synthetic") are left alone, and a provider that a real person's health
    /// record refers to is kept with the reason.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Test_pets_and_providers_are_removed_and_real_and_referenced_ones_are_kept()
    {
        var person = fx.NewPerson("Cleanup");
        using var _ = DbFixture.As(person.Login);
        var tag = Tag();
        var tools = fx.Get<PetsTools>();
        var junkPet = "Portal-" + tag;
        var realPet = "Example Real Cat " + tag;
        await tools.AddPet(junkPet, "Cat");
        await tools.AddPet(realPet, "Cat");
        // Left in a real database by the live care share check. Only the exact name is a test pet.
        var liveCheckPet = "Synthetic Pet Share";
        var lookalikePet = liveCheckPet + " " + tag;
        await tools.AddPet(liveCheckPet, "Cat");
        await tools.AddPet(lookalikePet, "Cat");
        var realProvider = await AddProvider("Example Health " + tag);
        var syntheticSounding = await AddProvider("Synthetic Health Partners " + tag);
        await AddProvider("Example Health " + tag + "-0a1b2c3d");
        await AddProvider("Epic-" + tag);
        var referenced = await AddProvider("Provider-" + tag + "ab");
        await AddRecord(await AddSubject("Example Person " + tag), referenced.Id);

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await RunCleanup(connection, transaction);
        var outcomes = new Dictionary<string, (string Outcome, string? Reason)>();
        await using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT name, outcome, reason FROM cleanup_result";
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                outcomes[reader.GetString(0)] = (
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2)
                );
            }
        }
        var remainingPets = new List<string>();
        await using (var pets = connection.CreateCommand())
        {
            pets.Transaction = transaction;
            pets.CommandText =
                "SELECT \"DisplayName\" FROM core.data_subject WHERE \"DisplayName\" = ANY(@names)";
            pets.Parameters.AddWithValue("names", new[] { junkPet, realPet, liveCheckPet, lookalikePet });
            await using var reader = await pets.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                remainingPets.Add(reader.GetString(0));
            }
        }
        var remainingProviders = new List<string>();
        await using (var providers = connection.CreateCommand())
        {
            providers.Transaction = transaction;
            providers.CommandText =
                "SELECT \"Name\" FROM health.provider WHERE \"Name\" LIKE @pattern";
            providers.Parameters.AddWithValue("pattern", "%" + tag + "%");
            await using var reader = await providers.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                remainingProviders.Add(reader.GetString(0));
            }
        }
        await transaction.RollbackAsync();

        Assert.Equal("removed", outcomes[junkPet].Outcome);
        Assert.DoesNotContain(realPet, outcomes.Keys);
        Assert.Equal("removed", outcomes[liveCheckPet].Outcome);
        Assert.DoesNotContain(lookalikePet, outcomes.Keys);
        Assert.Equal([realPet, lookalikePet], remainingPets.Order(StringComparer.Ordinal));
        Assert.Equal("removed", outcomes["Epic-" + tag].Outcome);
        Assert.Equal("removed", outcomes["Example Health " + tag + "-0a1b2c3d"].Outcome);
        var kept = outcomes[referenced.Name];
        Assert.Equal("kept", kept.Outcome);
        Assert.Contains("still used by 1 health records", kept.Reason);
        Assert.DoesNotContain(realProvider.Name, outcomes.Keys);
        Assert.DoesNotContain(syntheticSounding.Name, outcomes.Keys);
        Assert.Equal(
            new[] { realProvider.Name, syntheticSounding.Name, referenced.Name }.OrderBy(
                n => n,
                StringComparer.Ordinal
            ),
            remainingProviders.OrderBy(n => n, StringComparer.Ordinal)
        );
    }

    /// <summary>
    /// A machine-named person goes with everything recorded about them, including records that only another test person reported, and
    /// the test provider only they used goes too. The report counts what goes, per person. A real-looking person, their sign-in,
    /// records, connection, bank link and test-named provider are all left exactly as they were.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Test_people_are_removed_with_their_records_and_real_people_keep_everything()
    {
        var tag = Tag();
        var child = fx.NewPerson("Child");
        var guardian = fx.NewPerson("P");
        var dependent = await AddSubject("Synthetic dependent " + Guid.NewGuid().ToString("N"));
        var real = await AddSubject(
            "Example Person " + tag,
            "https://signin.example.org/|synthetic|" + tag
        );
        var testOnly = await AddProvider("CcdaProv-" + tag);
        var shared = await AddProvider("Epic-" + tag);
        await AddRecord(child.Id, testOnly.Id, reporter: guardian.Id);
        await AddRecord(child.Id, shared.Id);
        await AddRecord(guardian.Id, testOnly.Id);
        await AddRecord(real, shared.Id);
        await AddConnection(child.Id, testOnly.Id, "https://fhir.example.org/r4");
        await AddConnection(real, shared.Id, "https://fhir.clinic.org/r4");
        await AddBankLink(child.Id, "item-" + Guid.NewGuid().ToString("N")[..10]);
        await AddBankLink(real, "SyntheticRealShapedItem" + tag);
        // The row-level-security test gives a person a pet profile too; it must not leave them stuck.
        await using (var pets = fx.Pets())
        {
            await pets.Database.ExecuteSqlInterpolatedAsync(
                $"""INSERT INTO pets.pet ("SubjectId", "Species", "BirthDateApproximate", "Status") VALUES ({child.Id}, 'cat', false, 'active')"""
            );
        }
        await using (var core = fx.Core())
        {
            core.Guardianships.Add(
                new Guardianship
                {
                    HouseholdId = fx.HouseholdId,
                    GuardianId = guardian.Id,
                    ChildId = child.Id,
                    StartsOn = new DateOnly(2020, 1, 1),
                }
            );
            await core.SaveChangesAsync();
        }

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        const string realData = """
            SELECT (SELECT count(*) FROM core.data_subject WHERE "Id" = @p0),
                   (SELECT count(*) FROM core.person_account WHERE "PersonId" = @p0),
                   (SELECT count(*) FROM health.resource WHERE "SubjectId" = @p0),
                   (SELECT count(*) FROM health.health_connection WHERE "SubjectId" = @p0),
                   (SELECT count(*) FROM finance.plaid_item WHERE "SubjectId" = @p0),
                   (SELECT count(*) FROM finance.account WHERE "SubjectId" = @p0)
            """;
        var before = await Execute(connection, transaction, realData, real);
        await RunCleanup(connection, transaction);
        var after = await Execute(connection, transaction, realData, real);
        var gone = await Execute(
            connection,
            transaction,
            """
            SELECT count(*) FROM core.data_subject WHERE "Id" IN (@p0, @p1, @p2)
            """,
            child.Id,
            guardian.Id,
            dependent
        );
        var childCounts = (
            await Execute(
                connection,
                transaction,
                "SELECT record, total FROM cleanup_count WHERE subject_id = @p0",
                child.Id
            )
        ).ToDictionary(r => r[0], r => r[1]);
        var providers = await Execute(
            connection,
            transaction,
            "SELECT name, outcome FROM cleanup_result WHERE name IN (@p0, @p1)",
            testOnly.Name,
            shared.Name
        );
        await transaction.RollbackAsync();

        Assert.Equal(["1", "1", "1", "1", "1", "1"], before.Single());
        Assert.Equal(before.Single(), after.Single());
        Assert.Equal("0", gone.Single()[0]);
        Assert.Equal("2", childCounts["health records"]);
        Assert.Equal("1", childCounts["health connections"]);
        Assert.Equal("1", childCounts["bank links"]);
        Assert.Equal("1", childCounts["bank accounts"]);
        Assert.Equal("1", childCounts["guardianships"]);
        Assert.Equal("1", childCounts["test sign-ins"]);
        Assert.Equal("1", childCounts["pet profiles"]);
        var outcomes = providers.ToDictionary(r => r[0], r => r[1]);
        Assert.Equal("removed", outcomes[testOnly.Name]);
        Assert.Equal("kept", outcomes[shared.Name]);
    }

    /// <summary>
    /// A person with a test-shaped name is still kept, with the reason and all their data, when something shows they may be real or
    /// that someone real depends on them: an unknown sign-in, bank link or health connection, a grant with a real person, or an
    /// append-only monitor event or commitment history.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_test_named_person_who_may_be_real_or_is_depended_on_is_kept_with_the_reason()
    {
        var tag = Tag();
        var provider = await AddProvider("Epic-" + tag);
        var signedIn = await AddSubject("Child-" + Tag(), "https://signin.example.org/|s|" + tag);
        var banked = await AddSubject("Owner-" + Tag());
        await AddBankLink(banked, "SyntheticRealShapedItem" + tag);
        var connected = await AddSubject("P-" + Tag());
        await AddConnection(connected, provider.Id, "https://fhir.clinic.org/r4");
        var granting = await AddSubject("Friend-" + Tag());
        var real = await AddSubject("Example Person " + tag);
        var monitored = fx.NewPerson("LongReminderIdentity");
        var committed = await AddSubject("Owner-" + Tag());
        await using (var core = fx.Core())
        {
            var commitment = new Commitment
            {
                HouseholdId = fx.HouseholdId,
                OwnerPersonId = committed,
                Title = "Synthetic chore " + tag,
                TitleKey = "synthetic chore " + tag,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            core.Commitments.Add(commitment);
            core.CommitmentEvents.Add(
                new CommitmentEvent
                {
                    HouseholdId = fx.HouseholdId,
                    CommitmentId = commitment.Id,
                    ActorPersonId = committed,
                    Action = "created",
                    Visibility = commitment.Visibility,
                    At = commitment.CreatedAt,
                }
            );
            core.AccessGrants.Add(
                new AccessGrant
                {
                    HouseholdId = fx.HouseholdId,
                    SubjectId = real,
                    GranteeId = granting,
                    Domain = "health",
                }
            );
            await core.SaveChangesAsync();
        }

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await Execute(
            connection,
            transaction,
            """
            WITH session AS (
                INSERT INTO core.mobile_session ("Id", "HouseholdId", "PersonId", "AccountId", "SessionHash", "Platform", "Label", "LastSeen", "LoginHash")
                SELECT gen_random_uuid(), "HouseholdId", "PersonId", "Id", @p1, 'android', 'Synthetic phone', now(), decode('00', 'hex')
                FROM core.person_account WHERE "PersonId" = @p0
                RETURNING "Id", "HouseholdId", "PersonId", "AccountId")
            INSERT INTO core.monitor_event ("Version", "HouseholdId", "PersonId", "AccountId", "SessionId", "State", "Operation", "IntervalDays", "At")
            SELECT gen_random_uuid(), "HouseholdId", "PersonId", "AccountId", "Id", 'active', 'enable', 1, now() FROM session
            """,
            monitored.Id,
            "synthetic-" + tag
        );
        await RunCleanup(connection, transaction);
        var results = (
            await Execute(
                connection,
                transaction,
                """
                SELECT d."Id", r.outcome, r.reason
                FROM core.data_subject AS d JOIN cleanup_result AS r ON r.name = d."DisplayName"
                WHERE d."Id" = ANY(@p0)
                """,
                new[] { signedIn, banked, connected, granting, monitored.Id, committed }
            )
        ).ToDictionary(r => Guid.Parse(r[0]));
        await transaction.RollbackAsync();

        Assert.All(results.Values, r => Assert.Equal("kept", r[1]));
        Assert.Contains("sign-in identity", results[signedIn][2]);
        Assert.Contains("bank link", results[banked][2]);
        Assert.Contains("health system connection", results[connected][2]);
        Assert.Contains("sharing grant", results[granting][2]);
        Assert.Contains("append-only", results[monitored.Id][2]);
        Assert.Contains("commitment_event", results[committed][2]);
    }

    /// <summary>
    /// With monitor history included, only a test person whose events are all their own goes, with those events. A real
    /// person's events, a test person with another blocker or linked to someone else's account, and the other append-only
    /// logs are unchanged, and the protection is enabled again afterwards.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Monitor_history_goes_only_with_qualifying_test_people()
    {
        var qualifies = fx.NewPerson("P").Id;
        var real = await AddSubject(
            "Example Person " + Tag(),
            "https://signin.example.org/|synthetic|" + Tag()
        );
        var signedIn = await AddSubject("Child-" + Tag(), "https://signin.example.org/|s|" + Tag());
        var borrowing = fx.NewPerson("P").Id;

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        var realAccount = Guid.Parse(
            (
                await Execute(
                    connection,
                    transaction,
                    "SELECT \"Id\" FROM core.person_account WHERE \"PersonId\" = @p0",
                    real
                )
            ).Single()[0]
        );
        await AddMonitorEvent(connection, transaction, qualifies);
        await AddMonitorEvent(connection, transaction, real);
        await AddMonitorEvent(connection, transaction, signedIn);
        await AddMonitorEvent(connection, transaction, borrowing, realAccount);
        // Row-level security hides a removed person's log rows, so what is compared is every table's protection.
        const string triggers = """
            SELECT string_agg(tgrelid::regclass::text || '.' || tgname || '=' || tgenabled::text, ',' ORDER BY 1)
            FROM pg_trigger WHERE NOT tgisinternal
            """;
        var triggersBefore = await Execute(connection, transaction, triggers);
        await IncludeMonitorHistory(connection, transaction);
        await RunCleanup(connection, transaction);
        var events = await Execute(
            connection,
            transaction,
            """
            SELECT (SELECT count(*) FROM core.monitor_event WHERE "PersonId" = @p0),
                   (SELECT count(*) FROM core.monitor_event WHERE "PersonId" = @p1),
                   (SELECT count(*) FROM core.monitor_event WHERE "PersonId" = @p2),
                   (SELECT count(*) FROM core.monitor_event WHERE "PersonId" = @p3),
                   (SELECT count(*) FROM core.data_subject WHERE "Id" = @p0),
                   (SELECT total FROM cleanup_count WHERE subject_id = @p0 AND record = 'reminder monitor events')
            """,
            qualifies,
            real,
            signedIn,
            borrowing
        );
        var triggersAfter = await Execute(connection, transaction, triggers);
        await AssertProtected(connection, transaction, real);
        await transaction.RollbackAsync();

        Assert.Equal(["0", "1", "1", "1", "0", "1"], events.Single());
        Assert.Equal(triggersBefore.Single(), triggersAfter.Single());
    }

    /// <summary>
    /// A committed run removes the history and leaves both triggers enabled, and a second run removes nothing more. It
    /// runs in its own new household, which row-level security keeps apart from every other test's rows. The app assumes
    /// one household per database, so the run must leave that household empty and the test deletes it.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_committed_run_restores_the_protection_and_a_second_run_removes_nothing()
    {
        var household = Guid.NewGuid();
        var person = Guid.NewGuid();
        // The cleanup defines temporary functions, so each run needs its own session, as each psql run has.
        var sessions = new NpgsqlConnectionStringBuilder(fx.ConnectionString) { Pooling = false };
        await using var connection = new NpgsqlConnection(sessions.ConnectionString);
        await connection.OpenAsync();
        try
        {
            await using (var setup = await BeginHousehold(connection, household))
            {
                // A committed cleanup is only safe where row-level security confines it to this household.
                var role = await Execute(
                    connection,
                    setup,
                    "SELECT rolsuper OR rolbypassrls FROM pg_roles WHERE rolname = current_user"
                );
                Assert.Equal("False", role.Single()[0]);
                await AddHouseholdPerson(connection, setup, household, person);
                await setup.CommitAsync();
            }

            var removed = new List<string>();
            for (var run = 0; run < 2; run++)
            {
                await using var session = new NpgsqlConnection(sessions.ConnectionString);
                await session.OpenAsync();
                await using var apply = await BeginHousehold(session, household);
                await IncludeMonitorHistory(session, apply);
                await RunCleanup(session, apply);
                var count = await Execute(
                    session,
                    apply,
                    "SELECT count(*) FROM cleanup_result WHERE outcome = 'removed'"
                );
                removed.Add(count.Single()[0]);
                await apply.CommitAsync();
            }

            await using var check = await BeginHousehold(connection, household);
            var left = await Execute(
                connection,
                check,
                """
                SELECT (SELECT count(*) FROM core.monitor_event WHERE "PersonId" = @p0),
                       (SELECT string_agg(tgenabled::text, '') FROM pg_trigger
                        WHERE tgrelid = 'core.monitor_event'::regclass AND NOT tgisinternal)
                """,
                person
            );
            await check.RollbackAsync();

            Assert.Equal(["1", "0"], removed);
            Assert.Equal(["0", "OO"], left.Single());
        }
        finally
        {
            await using var tidy = await BeginHousehold(connection, household);
            await Execute(
                connection,
                tidy,
                "DELETE FROM core.household WHERE \"Id\" = @p0",
                household
            );
            await tidy.CommitAsync();
        }
    }

    /// <summary>
    /// When removing a person with history fails, the whole run is aborted: every person and event is still there and
    /// the protection is still on.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_failed_history_removal_aborts_the_whole_run()
    {
        var removable = fx.NewPerson("P").Id;
        var failing = fx.NewPerson("P").Id;

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await AddMonitorEvent(connection, transaction, removable);
        await AddMonitorEvent(connection, transaction, failing);
        await transaction.SaveAsync("before");
        await Execute(
            connection,
            transaction,
            $"""
            CREATE FUNCTION pg_temp.refuse() RETURNS trigger LANGUAGE plpgsql AS
                $$ BEGIN RAISE EXCEPTION 'synthetic forced failure'; END $$;
            CREATE TRIGGER synthetic_refuse BEFORE DELETE ON core.data_subject
                FOR EACH ROW WHEN (OLD."Id" = '{failing}') EXECUTE FUNCTION pg_temp.refuse();
            """
        );
        await IncludeMonitorHistory(connection, transaction);
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            RunCleanup(connection, transaction)
        );
        await transaction.RollbackAsync("before");
        var left = await Execute(connection, transaction, EventsOf, removable, failing);
        await AssertProtected(connection, transaction, failing);
        await transaction.RollbackAsync();

        Assert.Contains("synthetic forced failure", error.MessageText);
        Assert.Contains("nothing was changed", error.MessageText);
        Assert.Equal(["1", "1"], left.Single());
    }

    private const string EventsOf = """
        SELECT (SELECT count(*) FROM core.monitor_event WHERE "PersonId" = @p0),
               (SELECT count(*) FROM core.monitor_event WHERE "PersonId" = @p1)
        """;

    private static async Task<NpgsqlTransaction> BeginHousehold(
        NpgsqlConnection connection,
        Guid household
    )
    {
        var transaction = await connection.BeginTransactionAsync();
        await Execute(
            connection,
            transaction,
            "SELECT set_config('guardianeye.household_id', @p0, true)",
            household.ToString()
        );
        return transaction;
    }

    /// <summary>Saves a new household with one test person who has a sign-in and one monitor event.</summary>
    private static async Task AddHouseholdPerson(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid household,
        Guid person
    )
    {
        await using var core = new CoreDbContext(
            new DbContextOptionsBuilder<CoreDbContext>().UseNpgsql(connection).Options
        );
        await core.Database.UseTransactionAsync(transaction);
        core.Households.Add(new Household { Id = household, Name = "Synthetic cleanup household" });
        core.DataSubjects.Add(
            new DataSubject
            {
                Id = person,
                HouseholdId = household,
                Kind = DataSubjectKind.Person,
                DisplayName = "P-" + Tag(),
            }
        );
        core.PersonAccounts.Add(
            new PersonAccount
            {
                HouseholdId = household,
                Login = "https://test.example/|" + Tag(),
                PersonId = person,
            }
        );
        await core.SaveChangesAsync();
        await AddMonitorEvent(connection, transaction, person);
    }

    /// <summary>Update, delete and truncate of the monitor history are all refused.</summary>
    private static async Task AssertProtected(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid person
    )
    {
        foreach (
            var sql in new[]
            {
                $"UPDATE core.monitor_event SET \"Operation\" = 'x' WHERE \"PersonId\" = '{person}'",
                $"DELETE FROM core.monitor_event WHERE \"PersonId\" = '{person}'",
                "TRUNCATE core.monitor_event",
            }
        )
        {
            await transaction.SaveAsync("protected");
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                Execute(connection, transaction, sql)
            );
            Assert.Contains("append-only", error.MessageText);
            await transaction.RollbackAsync("protected");
        }
    }

    /// <summary>
    /// A test person's vehicle goes with its history; one that a kept person also uses stays, and so does the test person on it.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Test_vehicles_are_removed_and_a_vehicle_shared_with_a_real_person_is_kept()
    {
        var alone = await AddSubject("Own-" + Tag());
        var sharing = await AddSubject("Drv-" + Tag());
        var real = await AddSubject("Example Person " + Tag());
        await AddVehicle(alone, alone);
        await AddVehicle(real, sharing);

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await RunCleanup(connection, transaction);
        var left = await Execute(
            connection,
            transaction,
            """
            SELECT (SELECT count(*) FROM core.data_subject WHERE "Id" = @p0),
                   (SELECT count(*) FROM vehicles.vehicle WHERE "OwnerPersonId" = @p0),
                   (SELECT count(*) FROM vehicles.odometer_reading WHERE "RecordedByPersonId" = @p0),
                   (SELECT count(*) FROM core.data_subject WHERE "Id" = @p1),
                   (SELECT count(*) FROM vehicles.vehicle WHERE "OwnerPersonId" = @p2),
                   (SELECT count(*) FROM vehicles.odometer_reading WHERE "RecordedByPersonId" = @p1)
            """,
            alone,
            sharing,
            real
        );
        await transaction.RollbackAsync();

        Assert.Equal(["0", "0", "0", "1", "1", "1"], left.Single());
    }

    private async Task AddVehicle(Guid owner, Guid recorder)
    {
        await using var db = fx.Get<IDbContextFactory<VehiclesDbContext>>().CreateDbContext();
        var name = "synthetic " + Tag();
        var vehicle = new Vehicle
        {
            Name = name,
            NameKey = name,
            OwnerPersonId = owner,
            DistanceUnit = "mi",
        };
        db.Vehicles.Add(vehicle);
        if (recorder != owner)
            db.Drivers.Add(new VehicleDriver { VehicleId = vehicle.Id, PersonId = recorder });
        db.OdometerReadings.Add(
            new OdometerReading
            {
                VehicleId = vehicle.Id,
                Value = 100,
                ReadOn = new DateOnly(2026, 1, 1),
                Source = "manual",
                RecordedByPersonId = recorder,
            }
        );
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// A test person's goals go with their check-ins, pauses and shares to other test people. A share between a test
    /// person and a kept person, in either direction, keeps the test person and leaves the share alone.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Test_peoples_goals_are_removed_and_goal_shares_with_kept_people_block()
    {
        var owner = await AddSubject("Goal-" + Tag());
        var reader = await AddSubject("Goal-" + Tag());
        var sharingOut = await AddSubject("Goal-" + Tag());
        var sharedWith = await AddSubject("Goal-" + Tag());
        var real = await AddSubject("Example Person " + Tag());
        await using (var core = fx.Core())
        {
            Goal AddGoal(Guid person, params Guid[] grantees)
            {
                var title = "Synthetic goal " + Tag();
                var goal = new Goal
                {
                    HouseholdId = fx.HouseholdId,
                    OwnerPersonId = person,
                    Title = title,
                    TitleKey = title.ToLowerInvariant(),
                    Target = 1,
                    Unit = "pages",
                    TimeZone = "Etc/UTC",
                    StartsOn = new DateOnly(2026, 1, 1),
                    CreatedBy = "synthetic",
                };
                core.Add(goal);
                foreach (var grantee in grantees)
                    core.Add(
                        new GoalShare
                        {
                            HouseholdId = fx.HouseholdId,
                            GoalId = goal.Id,
                            GranteePersonId = grantee,
                            CreatedBy = person,
                        }
                    );
                return goal;
            }
            var removed = AddGoal(owner, reader);
            var entry = new GoalCheckIn
            {
                HouseholdId = fx.HouseholdId,
                GoalId = removed.Id,
                Date = new DateOnly(2026, 1, 1),
                Amount = 1,
                RecordedBy = "synthetic",
                IsSuperseded = true,
            };
            core.Add(entry);
            core.Add(
                new GoalCheckIn
                {
                    HouseholdId = fx.HouseholdId,
                    GoalId = removed.Id,
                    Date = entry.Date,
                    Amount = 2,
                    RecordedBy = "synthetic",
                    SupersedesId = entry.Id,
                }
            );
            core.Add(
                new GoalPause
                {
                    HouseholdId = fx.HouseholdId,
                    GoalId = removed.Id,
                    StartsOn = entry.Date,
                }
            );
            AddGoal(sharingOut, real);
            AddGoal(real, sharedWith);
            await core.SaveChangesAsync();
        }

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await RunCleanup(connection, transaction);
        var results = (
            await Execute(
                connection,
                transaction,
                """
                SELECT d."Id", p.removed, p.reason
                FROM cleanup_person AS p JOIN core.data_subject AS d ON d."Id" = p.id
                WHERE d."Id" = ANY(@p0)
                """,
                new[] { sharingOut, sharedWith }
            )
        ).ToDictionary(r => Guid.Parse(r[0]));
        var left = await Execute(
            connection,
            transaction,
            """
            SELECT (SELECT count(*) FROM core.data_subject WHERE "Id" IN (@p0, @p1)),
                   (SELECT count(*) FROM core.goal WHERE "OwnerPersonId" = @p0),
                   (SELECT count(*) FROM core.goal_share AS s JOIN core.goal AS g ON g."Id" = s."GoalId"
                    WHERE g."OwnerPersonId" = @p2)
            """,
            owner,
            reader,
            real
        );
        await transaction.RollbackAsync();

        Assert.Equal(["0", "0", "1"], left.Single());
        Assert.Equal(2, results.Count);
        Assert.All(results.Values, r => Assert.Contains("goal share", r[2]));
    }

    /// <summary>
    /// A test person's smart home entities and history go with them, and household-wide ones stay. A test person whose entity holds
    /// history that the household or a kept person can see is kept, with the reason.
    /// </summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Test_peoples_smart_home_records_are_removed_and_history_others_see_blocks()
    {
        var owner = await AddSubject("Owner-" + Tag());
        var householdHistory = await AddSubject("Owner-" + Tag());
        var keptHistory = await AddSubject("Owner-" + Tag());
        var real = await AddSubject("Example Person " + Tag());
        var connectionId = Guid.NewGuid();
        var householdEntity = Guid.NewGuid();
        await using (var db = fx.Get<IDbContextFactory<SmartHomeDbContext>>().CreateDbContext())
        {
            // Disconnected, so it never competes for the household's one live hub.
            db.Add(
                new SmartHomeConnection
                {
                    Id = connectionId,
                    HouseholdId = fx.HouseholdId,
                    Origin = "http://hub.test.example",
                    Status = SmartHomeConnection.Disconnected,
                    ConnectedBy = "synthetic",
                }
            );
            var run = new SmartHomeSyncRun
            {
                HouseholdId = fx.HouseholdId,
                ConnectionId = connectionId,
                Actor = "synthetic",
                Outcome = "ok",
            };
            db.Add(run);
            void AddEntity(Guid id, Guid? audience, params Guid?[] history)
            {
                db.Add(
                    new SmartHomeEntity
                    {
                        Id = id,
                        HouseholdId = fx.HouseholdId,
                        ConnectionId = connectionId,
                        ExternalId = "sensor.synthetic_" + id.ToString("N"),
                        SubjectId = audience,
                        Name = "Synthetic sensor",
                        Domain = "sensor",
                    }
                );
                for (var i = 0; i < history.Length; i++)
                    db.Add(
                        new SmartHomeStateChange
                        {
                            HouseholdId = fx.HouseholdId,
                            EntityId = id,
                            SubjectId = history[i],
                            State = "1",
                            SourceUpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(i),
                            SyncRunId = run.Id,
                        }
                    );
            }
            AddEntity(Guid.NewGuid(), owner, owner);
            AddEntity(householdEntity, null, null, owner);
            AddEntity(Guid.NewGuid(), householdHistory, null, householdHistory);
            AddEntity(Guid.NewGuid(), keptHistory, real, keptHistory);
            await db.SaveChangesAsync();
        }

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await RunCleanup(connection, transaction);
        var results = (
            await Execute(
                connection,
                transaction,
                "SELECT id, removed, reason FROM cleanup_person WHERE id = ANY(@p0)",
                new[] { owner, householdHistory, keptHistory }
            )
        ).ToDictionary(r => Guid.Parse(r[0]));
        var left = await Execute(
            connection,
            transaction,
            """
            SELECT (SELECT count(*) FROM smarthome.entity WHERE "SubjectId" = @p0),
                   (SELECT count(*) FROM smarthome.state_change WHERE "SubjectId" = @p0),
                   (SELECT count(*) FROM smarthome.state_change WHERE "EntityId" = @p1 AND "SubjectId" IS NULL),
                   (SELECT count(*) FROM smarthome.entity WHERE "SubjectId" IN (@p2, @p3)),
                   (SELECT count(*) FROM smarthome.state_change AS c JOIN smarthome.entity AS e ON e."Id" = c."EntityId"
                    WHERE e."SubjectId" IN (@p2, @p3))
            """,
            owner,
            householdEntity,
            householdHistory,
            keptHistory
        );
        await transaction.RollbackAsync();

        Assert.Equal(["0", "0", "1", "2", "4"], left.Single());
        Assert.Equal("True", results[owner][1]);
        Assert.All(new[] { householdHistory, keptHistory }, id =>
        {
            Assert.Equal("False", results[id][1]);
            Assert.Contains("smart home entity", results[id][2]);
        });
    }

    /// <summary>
    /// Every table in the database is either one a removed person's rows are deleted from or one listed here with why not, so a
    /// migration that adds a table cannot silently leave test people's records behind.
    /// </summary>
    /// <returns>A task that completes when every table has been accounted for.</returns>
    [DbFact]
    public async Task Every_table_is_covered_by_the_person_cleanup()
    {
        string[] notPerPerson =
        [
            // Shared by the household.
            "core.household",
            "health.provider",
            // The launcher entries name no person.
            "core.connected_service",
            // The inbound webhook and its events name no person.
            "core.inbound_webhook",
            "core.inbound_event",
            "pets.clinic",
            // The household's Home Assistant link and its reads of it; neither names a person.
            "smarthome.connection",
            "smarthome.sync_run",
            // Append-only history, which stays.
            "smarthome.control_event",
            "core.access_log",
            "core.grant_event",
            "core.monitor_event",
            "core.commitment_event",
            "core.call_recording_audit",
            // The home server's own state, which belongs to no person.
            "core.host_alert",
            "core.attachment_audit",
            "health.change_log",
            "finance.change_log",
            "pets.change_log",
            // Removed with the pet profile they belong to.
            "pets.condition",
            "pets.medication",
            "pets.visit",
            "pets.measurement",
            "pets.vaccination",
            "pets.pet_alias",
            "pets.extraction_candidate",
        ];
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await RunCleanup(connection, transaction);
        var missing = await Execute(
            connection,
            transaction,
            """
            SELECT schemaname || '.' || tablename
            FROM pg_tables
            WHERE schemaname IN ('core', 'health', 'finance', 'pets', 'smarthome', 'vehicles', 'wellness') AND tablename <> '__ef_migrations_history'
              AND schemaname || '.' || tablename <> ALL(@p0)
              AND schemaname || '.' || tablename NOT IN (SELECT target FROM cleanup_step)
            ORDER BY 1
            """,
            (object)notPerPerson
        );
        await transaction.RollbackAsync();

        Assert.True(
            missing.Count == 0,
            $"scripts/sql/cleanup-test-data.sql does not say what happens to a test person's rows in: {string.Join(", ", missing.Select(r => r[0]))}. Next step: add a cleanup_step row for each, or list it here with why not."
        );
    }

    /// <summary>
    /// The person rule matches every name the tests give people (each prefix passed to NewPerson in the test sources, so a new one
    /// cannot be forgotten) and nothing that merely resembles one.
    /// </summary>
    /// <returns>A task that completes when every name has been checked.</returns>
    [DbFact]
    public async Task The_person_rule_matches_every_test_prefix_and_no_lookalike()
    {
        var prefixes = Directory
            .EnumerateFiles(Path.Combine(Root, "Sailfold.Tests"), "*.cs")
            .SelectMany(file =>
                System.Text.RegularExpressions.Regex.Matches(
                    File.ReadAllText(file),
                    "NewPerson\\(\"([A-Za-z]+)\"\\)"
                )
            )
            .Select(m => m.Groups[1].Value)
            .Append("P")
            .Distinct()
            .ToList();
        var guid = Guid.NewGuid();
        var matching = prefixes
            .Select(prefix => prefix + "-1f0369c0")
            .Append("Synthetic dependent " + guid.ToString("N"))
            .Append(guid.ToString());
        string[] lookalikes =
        [
            "Child",
            "Child-1f0369c",
            "Child-1f0369c00",
            "Child-1F0369C0",
            "child-1f0369c0",
            "Children-1f0369c0",
            "Example Child-1f0369c0",
            "Child-1f0369c0 Example",
            "Mary-1f0369c0",
            "Synthetic dependent",
            "Synthetic Person",
        ];

        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await RunCleanup(connection, transaction);
        foreach (
            var (name, expected) in matching
                .Select(n => (n, "True"))
                .Concat(lookalikes.Select(n => (n, "False")))
        )
        {
            var row = await Execute(
                connection,
                transaction,
                "SELECT pg_temp.is_test_person(@p0)",
                name
            );
            Assert.True(
                row.Single()[0] == expected,
                $"pg_temp.is_test_person('{name}') returned {row.Single()[0]}, expected {expected}. Next step: update the name pattern in scripts/sql/cleanup-test-data.sql."
            );
        }
        await transaction.RollbackAsync();
    }

    /// <summary>
    /// The SQL's provider rule must give the same answer as <see cref="ProviderNameMatcher.IsTestEntry">ProviderNameMatcher.IsTestEntry</see>
    /// for machine-made names, real names and explicit test kinds, so the cleanup never deletes a provider the product treats as real.
    /// </summary>
    /// <returns>A task that completes when every name has been compared.</returns>
    [DbFact]
    public async Task The_sql_provider_rule_agrees_with_the_shared_classifier()
    {
        (string Name, string? Kind)[] cases =
        [
            ("Epic-1a2b3c4d", null),
            ("Prov-1a2b3c4d", ""),
            ("Provider-1A2B3C4D", null),
            ("Provider-6d040a4bfb", null),
            ("CcdaProv-54febf23", null),
            ("Synthetic provider 3f2504e0-4f89-11d3-9a0c-0305e82c3301", null),
            ("Synthetic 3f2504e04f8911d39a0c0305e82c3301", null),
            ("Synthetic long identity provider 3f2504e04f8911d39a0c0305e82c3301", " "),
            ("Anything at all", "test"),
            ("Anything at all", " TEST "),
            ("Brookfield OneChart", null),
            ("Cedar Grove Community Health Inc.", "Community health center"),
            ("Epic Systems Clinic", null),
            ("Synthetic Health Partners", null),
            ("Synthetic other provider", null),
            ("Epic-1a2b3c4d", "Health system (Epic)"),
            ("Provider-6d040a4bfbc", null),
            ("CcdaProv Health", null),
        ];
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await using var transaction = await BeginScoped(connection);
        await RunCleanup(connection, transaction);
        foreach (var (name, kind) in cases)
        {
            await using var ask = connection.CreateCommand();
            ask.Transaction = transaction;
            ask.CommandText = "SELECT pg_temp.is_test_provider(@name, @kind)";
            ask.Parameters.AddWithValue("name", name);
            ask.Parameters.AddWithValue("kind", (object?)kind ?? DBNull.Value);
            var sql = (bool)(await ask.ExecuteScalarAsync())!;
            Assert.True(
                sql == ProviderNameMatcher.IsTestEntry(name, kind),
                $"The cleanup SQL and ProviderNameMatcher.IsTestEntry disagree about '{name}' (kind '{kind}'): SQL says {sql}. Next step: keep the regexes in scripts/sql/cleanup-test-data.sql identical to the ones in ProviderNameMatcher."
            );
        }
        await transaction.RollbackAsync();
    }
}
