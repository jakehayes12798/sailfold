using Sailfold.Data;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Tests;

/// <summary>Which care reminders one linked account may see, against a real database with synthetic people.</summary>
public sealed class CareReminderVisibilityTests(DbFixture fx) : IClassFixture<DbFixture>
{
    [DbFact]
    public async Task An_account_sees_its_own_health_reminders_and_pet_reminders_only()
    {
        var me = fx.NewPerson();
        var other = fx.NewPerson();
        await using var core = fx.Core();
        var pet = new DataSubject { Kind = DataSubjectKind.Pet, DisplayName = "Synthetic pet" };
        core.DataSubjects.Add(pet);
        var mine = Reminder(me.Id, "health");
        var petCare = Reminder(pet.Id, "pets");
        var theirs = Reminder(other.Id, "health");
        // A domain that does not match the kind of subject is not shown either.
        var mislabelled = Reminder(me.Id, "pets");
        core.CareReminders.AddRange(mine, petCare, theirs, mislabelled);
        await core.SaveChangesAsync();
        Guid[] ids = [mine.Id, petCare.Id, theirs.Id, mislabelled.Id];
        var account = await core.PersonAccounts.AsNoTracking().SingleAsync(a => a.Login == me.Login);

        async Task<List<Guid>> SeenByAsync(PersonAccount who) =>
            await CareReminderVisibility.VisibleTo(core, who).Where(r => ids.Contains(r.Id)).Select(r => r.Id).ToListAsync();

        Assert.Equal(new[] { mine.Id, petCare.Id }.Order(), (await SeenByAsync(account)).Order());
        // An account that no longer matches its stored link sees nothing, pet reminders included.
        account.PersonId = other.Id;
        Assert.Empty(await SeenByAsync(account));
    }

    private static CareReminder Reminder(Guid subject, string domain) =>
        new()
        {
            SubjectId = subject,
            Domain = domain,
            EventKey = "synthetic-" + Guid.NewGuid().ToString("N"),
            ItemKind = "vaccination",
            ItemDisplay = "Synthetic reminder",
        };
}
