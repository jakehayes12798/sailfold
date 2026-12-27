using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>The single rule for which care reminders a linked account may see in the Activity feed or in a push notification.</summary>
public static class CareReminderVisibility
{
    /// <summary>Builds a query of the reminders one account may see; apply it before reading any label.</summary>
    /// <param name="db">The household-scoped Core context.</param>
    /// <param name="account">The linked account that would receive the event.</param>
    /// <returns>Own Health reminders and household Pets reminders, re-checking the account link in SQL.</returns>
    public static IQueryable<CareReminder> VisibleTo(CoreDbContext db, PersonAccount account) =>
        db
            .CareReminders.AsNoTracking()
            .Where(reminder =>
                reminder.HouseholdId == account.HouseholdId
                && db.PersonAccounts.Any(a =>
                    a.Id == account.Id
                    && a.PersonId == account.PersonId
                    && a.Login == account.Login
                    && a.HouseholdId == reminder.HouseholdId
                )
                && db.DataSubjects.Any(subject =>
                    subject.Id == reminder.SubjectId
                    && subject.HouseholdId == reminder.HouseholdId
                    && (
                        (
                            reminder.Domain == "health"
                            && subject.Kind == DataSubjectKind.Person
                            && subject.Id == account.PersonId
                        ) || (reminder.Domain == "pets" && subject.Kind == DataSubjectKind.Pet)
                    )
                )
            );
}
