using ModelContextProtocol;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Sailfold.Lens.Finance.Models;
using Sailfold.Lens.Health.Models;
using Sailfold.Lens.Vehicles;
using Sailfold.Lens.Vehicles.Models;
using Sailfold.Lens.Wellness;
using Sailfold.Lens.Wellness.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Sailfold.Tests;

/// <summary>Each integrity rule the database keeps (Issue #190) refuses a write that breaks it.</summary>
/// <param name="fx">A freshly migrated scratch database.</param>
public sealed class IntegrityRuleTests(DbFixture fx) : IClassFixture<DbFixture>
{
    private static readonly DateOnly Day = new(2026, 3, 10);

    /// <summary>Every value list the migrations add.</summary>
    public static TheoryData<string, string> ValueLists =>
        new()
        {
            { "core.data_subject", "kind" },
            { "core.care_reminder", "status" },
            { "core.care_reminder", "item_kind" },
            { "core.attachment", "record_kind" },
            { "core.fact_claim", "source_kind" },
            { "core.fact_claim", "claim_status" },
            { "core.location_sharing", "mode" },
            { "core.location_observation", "state" },
            { "commitments.commitment", "status" },
            { "media.watch_list_entry", "kind" },
            { "mobile.confirmed_action_proposal", "outcome" },
            { "health.connection", "status" },
            { "health.ingest_run", "outcome" },
            { "health.resource", "source_kind" },
            { "health.resource", "claim_status" },
            { "finance.plaid_item", "status" },
            { "finance.ingest_run", "outcome" },
            { "finance.recurring_decision", "status" },
            { "pets.pet", "status" },
            { "pets.condition", "status" },
            { "pets.extraction_candidate", "kind" },
            { "pets.extraction_candidate", "status" },
            { "vehicles.renewal", "kind" },
            { "vehicles.renewal", "closed_as" },
            { "smarthome.connection", "status" },
            { "smarthome.control_event", "outcome" },
            { "smarthome.sync_run", "outcome" },
        };

    /// <summary>A value outside a status or kind list is refused by that column's own check.</summary>
    /// <param name="table">The table with its schema.</param>
    /// <param name="column">The column.</param>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbTheory]
    [MemberData(nameof(ValueLists))]
    public async Task An_unknown_value_is_refused(string table, string column)
    {
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        // A temporary copy carries the real table's checks, so one column can be tried without building a whole row.
        await Execute(connection, $"CREATE TEMP TABLE probe (LIKE {table} INCLUDING CONSTRAINTS)");
        await Execute(
            connection,
            """
            DO $$ DECLARE c record; BEGIN
                FOR c IN SELECT attname FROM pg_attribute WHERE attrelid = 'probe'::regclass AND attnum > 0 AND attnotnull LOOP
                    EXECUTE format('ALTER TABLE probe ALTER COLUMN %I DROP NOT NULL', c.attname);
                END LOOP;
            END $$
            """);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            Execute(connection, $"INSERT INTO probe ({column}) VALUES ('nonsense')"));

        Assert.Equal($"ck_{table.Split('.')[1]}_{column}", error.ConstraintName);
    }

    /// <summary>A value list added later has to be tried above too.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Every_value_check_of_this_release_is_tried()
    {
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT conname FROM pg_constraint WHERE conname LIKE 'ck\\_%'", connection);
        var found = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                found.Add(reader.GetString(0));

        var tried = ValueLists.Select(row => $"ck_{row.Data.Item1.Split('.')[1]}_{row.Data.Item2}")
            .Append("ck_location_observation_point");
        // Two tables are named ingest_run and two connection, so names are compared as sets.
        Assert.Equal(tried.Distinct().Order(StringComparer.Ordinal), found.Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>Permission and availability states cannot retain any part of a location point.</summary>
    [DbFact]
    public async Task An_observation_point_requires_a_valid_state_and_accuracy()
    {
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        await Execute(connection, """
            CREATE TEMP TABLE location_probe (LIKE core.location_observation INCLUDING CONSTRAINTS);
            ALTER TABLE location_probe
                ALTER COLUMN owner_person_id DROP NOT NULL,
                ALTER COLUMN session_id DROP NOT NULL,
                ALTER COLUMN observed_at DROP NOT NULL,
                ALTER COLUMN received_at DROP NOT NULL,
                ALTER COLUMN created_at DROP NOT NULL,
                ALTER COLUMN updated_at DROP NOT NULL;
            """);
        foreach (var values in new[] { "('permission-denied', 0, 0, 30)", "('observed', 0, 0, NULL)" })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                Execute(connection, $"INSERT INTO location_probe (state, latitude, longitude, accuracy_meters) VALUES {values}"));
            Assert.Equal("ck_location_observation_point", error.ConstraintName);
        }
    }

    /// <summary>Names that differ only in letter case or surrounding space are one name.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_name_that_differs_only_in_case_or_space_is_refused_with_the_next_step()
    {
        var owner = fx.NewPerson().Id;
        await using (var core = fx.Core())
        {
            core.DataSubjects.Add(new DataSubject { Kind = DataSubjectKind.Person, DisplayName = "Synthetic Robin" });
            core.NamedLocations.Add(Location(owner, "cabin", shared: true));
            core.ConnectedMailboxes.Add(Mailbox(owner, "bills", shared: true));
            await core.SaveChangesAsync();
        }
        await using (var health = fx.Health())
        {
            health.Providers.Add(new Provider { Name = "Synthetic Clinic" });
            await health.SaveChangesAsync();
        }

        await Refused("ux_data_subject_kind_name", fx.Core(), db =>
            db.DataSubjects.Add(new DataSubject { Kind = DataSubjectKind.Person, DisplayName = " synthetic robin " }));
        await Refused("ux_provider_name", fx.Health(), db => db.Providers.Add(new Provider { Name = "synthetic clinic " }));
        await Refused("ux_location_owner_name", fx.Core(), db => db.NamedLocations.Add(Location(owner, "Cabin ", shared: false)));
        var other = fx.NewPerson().Id;
        await Refused("ux_location_shared_name", fx.Core(), db => db.NamedLocations.Add(Location(other, "CABIN", shared: true)));
        await Refused("ux_mailbox_owner_alias", fx.Core(), db => db.ConnectedMailboxes.Add(Mailbox(owner, " Bills", shared: false)));
        await Refused("ux_mailbox_shared_alias", fx.Core(), db => db.ConnectedMailboxes.Add(Mailbox(other, "BILLS", shared: true)));
    }

    /// <summary>An import or sync saves record by record, so its clash message does not claim that nothing changed.</summary>
    /// <param name="constraint">The rule two imports or syncs can clash on.</param>
    [Theory]
    [InlineData("ex_resource_one_current")]
    [InlineData("ux_transaction_one_current")]
    public void A_clash_during_an_import_says_earlier_records_are_kept(string constraint)
    {
        var error = new PostgresException("synthetic", "ERROR", "ERROR", "23P01", constraintName: constraint);

        var message = IntegrityRules.Describe(error);

        Assert.Contains("Anything saved before this point is kept", message);
        Assert.DoesNotContain("Nothing was changed", message);
    }

    /// <summary>A record has one current version, also when the older one is made current again in the same save.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_second_current_version_is_refused()
    {
        var person = fx.NewPerson().Id;
        var resource = () => new HealthResource
        {
            SubjectId = person,
            ResourceType = "Condition",
            FhirId = "synthetic-1",
            Resource = "{}",
            ContentHash = Guid.NewGuid().ToString("N"),
            MappingVersion = "synthetic",
        };
        var first = resource();
        await using (var health = fx.Health())
        {
            health.Resources.Add(first);
            await health.SaveChangesAsync();
        }
        await Refused("ex_resource_one_current", fx.Health(), db => db.Resources.Add(resource()));

        await using (var health = fx.Health())
        {
            var next = resource();
            next.IsCurrent = false;
            health.Resources.Add(next);
            await health.SaveChangesAsync();
            next.IsCurrent = true;
            (await health.Resources.SingleAsync(r => r.Id == first.Id)).IsCurrent = false;
            await health.SaveChangesAsync();
        }

        var (item, account) = await Bank(person);
        var run = await Run(person, item);
        var transaction = (int version) => new FinanceTransaction
        {
            SubjectId = person,
            FinanceAccountId = account.Id,
            IngestRunId = run,
            PlaidTransactionId = "synthetic-" + item.Id,
            Version = version,
            Date = Day,
            Name = "Synthetic shop",
        };
        await using (var finance = fx.Finance())
        {
            finance.Transactions.Add(transaction(1));
            await finance.SaveChangesAsync();
        }
        await Refused("ux_transaction_one_current", fx.Finance(), db => db.Transactions.Add(transaction(2)));
    }

    /// <summary>A copied subject has to be the parent row's subject.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_subject_that_differs_from_the_parent_row_is_refused()
    {
        var owner = fx.NewPerson().Id;
        var other = fx.NewPerson().Id;
        var (item, account) = await Bank(owner);
        var ownersRun = await Run(owner, item);

        await Refused("fk_account_plaid_item_subject", fx.Finance(), db => db.Accounts.Add(Account(other, item)));
        await Refused("fk_ingest_run_plaid_item_subject", fx.Finance(), db =>
            db.IngestRuns.Add(new Lens.Finance.Models.IngestRun { SubjectId = other, PlaidItemId = item.Id, Actor = "synthetic" }));
        await Refused("fk_investment_holding_account_subject", fx.Finance(), db =>
            db.Holdings.Add(new InvestmentHolding { SubjectId = other, FinanceAccountId = account.Id, PlaidSecurityId = "synthetic" }));
        await Refused("fk_transaction_account_subject", fx.Finance(), db =>
            db.Transactions.Add(new FinanceTransaction
            {
                SubjectId = other,
                FinanceAccountId = account.Id,
                IngestRunId = ownersRun,
                PlaidTransactionId = "synthetic-mismatch",
                Date = Day,
                Name = "Synthetic shop",
            }));

        var claim = Claim(owner, "synthetic-key");
        await using (var core = fx.Core())
        {
            core.FactClaims.Add(claim);
            await core.SaveChangesAsync();
        }
        await Refused("fk_fact_claim_superseded_subject", fx.Core(), db =>
        {
            var next = Claim(other, "synthetic-next");
            next.SupersedesId = claim.Id;
            db.FactClaims.Add(next);
        });
        var theirs = Claim(other, "synthetic-theirs");
        await using (var core = fx.Core())
        {
            core.FactClaims.Add(theirs);
            await core.SaveChangesAsync();
        }
        await Refused("fk_fact_conflict_existing_subject", fx.Core(), db => db.FactConflicts.Add(Conflict(owner, theirs.Id, claim.Id, null)));
        await Refused("fk_fact_conflict_incoming_subject", fx.Core(), db => db.FactConflicts.Add(Conflict(owner, claim.Id, theirs.Id, null)));
        await Refused("fk_fact_conflict_resolved_subject", fx.Core(), db => db.FactConflicts.Add(Conflict(owner, claim.Id, claim.Id, theirs.Id)));

        var run = new Lens.Health.Models.IngestRun { SubjectId = owner, Actor = "synthetic", MapperVersion = "synthetic" };
        await using (var health = fx.Health())
        {
            health.IngestRuns.Add(run);
            await health.SaveChangesAsync();
        }
        var resource = () => new HealthResource
        {
            SubjectId = other,
            ResourceType = "Condition",
            FhirId = "synthetic-mismatch",
            Resource = "{}",
            ContentHash = Guid.NewGuid().ToString("N"),
            MappingVersion = "synthetic",
        };
        await Refused("fk_resource_ingest_run_subject", fx.Health(), db =>
        {
            var row = resource();
            row.IngestRunId = run.Id;
            db.Resources.Add(row);
        });
        await Refused("fk_resource_fact_claim_subject", fx.Health(), db =>
        {
            var row = resource();
            row.FactClaimId = claim.Id;
            db.Resources.Add(row);
        });

        var device = new UsageDevice { Id = Guid.NewGuid(), SubjectId = owner, Access = "granted", TimeZone = "Etc/UTC" };
        var usage = (Guid subject) => new UsageDay
        {
            DeviceId = device.Id,
            Date = Day,
            SubjectId = subject,
            StartsAt = DateTimeOffset.UnixEpoch,
            EndsAt = DateTimeOffset.UnixEpoch.AddDays(1),
            TimeZone = "Etc/UTC",
        };
        await using (var wellness = Wellness())
        {
            wellness.Devices.Add(device);
            await wellness.SaveChangesAsync();
        }
        await Refused("fk_usage_day_device_subject", Wellness(), db => db.Days.Add(usage(other)));
        await using (var wellness = Wellness())
        {
            wellness.Days.Add(usage(owner));
            await wellness.SaveChangesAsync();
        }
        await Refused("fk_usage_app_day_subject", Wellness(), db =>
            db.Apps.Add(new AppUsage { DeviceId = device.Id, Date = Day, Package = "com.example.reader", SubjectId = other, Seconds = 1 }));
    }

    /// <summary>A pet or the household cannot own what a person owns, and a subject cannot turn into one later.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task A_pet_cannot_own_a_persons_record()
    {
        var pet = new DataSubject { Kind = DataSubjectKind.Pet, DisplayName = "Synthetic pet" };
        await using (var core = fx.Core())
        {
            core.DataSubjects.Add(pet);
            await core.SaveChangesAsync();
        }

        await Refused("owner_is_person", fx.Core(), db => db.Goals.Add(new Goal
        {
            OwnerPersonId = pet.Id, Title = "Synthetic", TitleKey = "synthetic", Target = 1, Unit = "pages",
            Period = "daily", TimeZone = "Etc/UTC", CreatedBy = "synthetic", StartsOn = Day,
        }));
        await Refused("owner_is_person", fx.Core(), db => db.Commitments.Add(new Commitment
        {
            OwnerPersonId = pet.Id, Title = "Synthetic", TitleKey = "synthetic",
            Status = CommitmentStatus.Open, Visibility = CommitmentVisibility.Private,
        }));
        await Refused("owner_is_person", fx.Core(), db => db.ConnectedMailboxes.Add(Mailbox(pet.Id, "pet-mail", shared: false)));
        await Refused("owner_is_person", fx.Core(), db => db.NamedLocations.Add(Location(pet.Id, "kennel", shared: false)));
        await Refused("owner_is_person", new VehiclesDbContext(
            fx.Get<DbContextOptions<VehiclesDbContext>>()), db =>
            db.Vehicles.Add(new Vehicle { OwnerPersonId = pet.Id, Name = "Synthetic", NameKey = "synthetic" }));

        var person = fx.NewPerson().Id;
        await using var after = fx.Core();
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            after.Database.ExecuteSqlAsync($"UPDATE core.data_subject SET kind = 'Pet' WHERE id = {person}"));
        Assert.Equal("data_subject_kind_is_fixed", error.ConstraintName);
    }

    /// <summary>Guardianships of one pair, and pauses of one goal, may not share a day.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Overlapping_ranges_are_refused()
    {
        var guardian = fx.NewPerson().Id;
        var child = fx.NewPerson().Id;
        var goal = new Goal
        {
            OwnerPersonId = guardian, Title = "Synthetic", TitleKey = "synthetic", Target = 1, Unit = "pages",
            Period = "daily", TimeZone = "Etc/UTC", CreatedBy = "synthetic", StartsOn = Day,
        };
        await using (var core = fx.Core())
        {
            core.Goals.Add(goal);
            core.Guardianships.Add(new Guardianship { GuardianId = guardian, ChildId = child, StartsOn = Day, EndsOn = Day.AddDays(5) });
            core.GoalPauses.Add(new GoalPause { GoalId = goal.Id, StartsOn = Day, EndsOn = Day.AddDays(5) });
            // A pause resumed before it began holds no day, so it clashes with nothing.
            core.GoalPauses.Add(new GoalPause { GoalId = goal.Id, StartsOn = Day.AddDays(30), EndsOn = Day });
            await core.SaveChangesAsync();
        }

        await Refused("ex_guardianship_overlap", fx.Core(), db =>
            db.Guardianships.Add(new Guardianship { GuardianId = guardian, ChildId = child, StartsOn = Day.AddDays(5) }));
        await Refused("ex_pause_overlap", fx.Core(), db =>
            db.GoalPauses.Add(new GoalPause { GoalId = goal.Id, StartsOn = Day.AddDays(5), EndsOn = Day.AddDays(9) }));
    }

    /// <summary>Adding the same guardian again keeps one row, and a name in other letters is refused with the next step.</summary>
    /// <returns>A task that completes when the assertions have run.</returns>
    [DbFact]
    public async Task Household_changes_stay_within_the_rules()
    {
        var guardian = fx.NewPerson();
        var child = fx.NewPerson();
        await using var core = fx.Core();
        var people = new HouseholdPeople(core, TimeProvider.System);

        await people.AddGuardianAsync(guardian.Name, child.Name);
        await people.AddGuardianAsync(guardian.Name, child.Name);

        Assert.Equal(1, await core.Guardianships.CountAsync(g => g.ChildId == child.Id));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => people.AddPersonAsync(guardian.Name.ToUpperInvariant()));
        Assert.Contains("different letter case", error.Message);
    }

    private WellnessDbContext Wellness() => fx.Get<IDbContextFactory<WellnessDbContext>>().CreateDbContext();

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    // The write is refused by that rule, and a tool caller is told what clashed and what to do.
    private static async Task Refused<T>(string constraint, T db, Action<T> write)
        where T : DbContext
    {
        await using (db)
        {
            write(db);
            var error = await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());

            Assert.Equal(constraint, Assert.IsType<PostgresException>(error.GetBaseException()).ConstraintName);
            if (constraint.StartsWith("fk_", StringComparison.Ordinal))
                return;
            var told = await Assert.ThrowsAsync<McpException>(() => ToolErrors.RunAsync<string>("a_tool", () => throw error));
            Assert.Contains("Next step:", told.Message);
        }
    }

    private static NamedLocation Location(Guid owner, string name, bool shared) =>
        new() { OwnerPersonId = owner, Name = name, IsShared = shared };

    private static ConnectedMailbox Mailbox(Guid owner, string alias, bool shared) =>
        new() { OwnerPersonId = owner, Alias = alias, IsShared = shared, TokenSecretId = "synthetic" };

    private static FinanceAccount Account(Guid subject, PlaidItem item) =>
        new()
        {
            SubjectId = subject,
            PlaidItemId = item.Id,
            PlaidAccountId = Guid.NewGuid().ToString("N"),
            Name = "Synthetic account",
            Type = "Depository",
        };

    private async Task<(PlaidItem Item, FinanceAccount Account)> Bank(Guid subject)
    {
        var item = new PlaidItem
        {
            SubjectId = subject,
            ItemId = Guid.NewGuid().ToString("N"),
            AccessTokenSecretId = "synthetic",
            InstitutionName = "Synthetic bank",
        };
        var account = Account(subject, item);
        await using var finance = fx.Finance();
        finance.PlaidItems.Add(item);
        await finance.SaveChangesAsync();
        finance.Accounts.Add(account);
        await finance.SaveChangesAsync();
        return (item, account);
    }

    private async Task<Guid> Run(Guid subject, PlaidItem item)
    {
        var run = new Lens.Finance.Models.IngestRun { SubjectId = subject, PlaidItemId = item.Id, Actor = "synthetic" };
        await using var finance = fx.Finance();
        finance.IngestRuns.Add(run);
        await finance.SaveChangesAsync();
        return run.Id;
    }

    private static FactClaim Claim(Guid subject, string key) =>
        new()
        {
            SubjectId = subject,
            Lens = "synthetic",
            FactKey = key,
            Value = "{}",
            SourceKind = "user",
            ClaimType = "fact",
            Source = "synthetic",
        };

    private static FactConflict Conflict(Guid subject, Guid existing, Guid incoming, Guid? resolved) =>
        new()
        {
            SubjectId = subject,
            Lens = "synthetic",
            FactKey = "synthetic",
            ExistingClaimId = existing,
            IncomingClaimId = incoming,
            ResolvedClaimId = resolved,
        };
}
