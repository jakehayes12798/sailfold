using Sailfold.Core;
using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>
/// Defines and maintains the people of the household: who they are, what they are called, which logins are theirs and who is
/// guardian of whom (ADR-0006). It lives with the core schema so every Lens and any administrative tool share one
/// definition. A person is identified by id everywhere, so a rename never touches the records that belong to them.
/// </summary>
public sealed class HouseholdPeople(CoreDbContext db, TimeProvider? clock = null)
{
    /// <summary>Adds a person to the household. Returns null (and changes nothing) when someone already has that name.</summary>
    public async Task<DataSubject?> AddPersonAsync(string name, CancellationToken ct = default)
    {
        name = RequireName(name);
        var namesakes = await NamesakesAsync(name, ct);
        if (namesakes.Any(s => s.DisplayName == name))
            return null;
        if (namesakes.Count > 0)
            throw new InvalidOperationException(
                "A person in the household already has this name in different letter case or spacing. For the same person, use the name as it is stored; for someone else, choose a different name. Nothing was changed."
            );
        var person = new DataSubject
        {
            Kind = DataSubjectKind.Person,
            DisplayName = name,
        };
        db.DataSubjects.Add(person);
        await db.SaveChangesAsync(ct);
        return person;
    }

    /// <summary>Changes how a person is named. Refuses a name another person already has.</summary>
    public async Task<DataSubject> RenamePersonAsync(
        string currentName,
        string newName,
        CancellationToken ct = default
    )
    {
        newName = RequireName(newName);
        var person = await FindPersonAsync(currentName, ct);
        if ((await NamesakesAsync(newName, ct)).Any(s => s.Id != person.Id))
            throw new InvalidOperationException(
                $"'{newName}' is already another person in this household. Choose a different name, or add a middle initial to tell them apart."
            );
        person.DisplayName = newName;
        await db.SaveChangesAsync(ct);
        return person;
    }

    /// <summary>Links a login (issuer|sub, or "local") to a person. Linking the same login to the same person again does nothing.</summary>
    public async Task<DataSubject> LinkAccountAsync(
        string login,
        string personName,
        CancellationToken ct = default
    )
    {
        var person = await FindPersonAsync(personName, ct);
        var existing = await db.PersonAccounts.FirstOrDefaultAsync(
            a => a.Login == login,
            ct
        );
        if (existing is not null && existing.PersonId != person.Id)
            throw new InvalidOperationException(
                "That login is already linked to a different person. If that is intended, remove that person's access with --remove-member first."
            );
        if (existing is null)
            db.PersonAccounts.Add(
                new PersonAccount
                {
                    Login = login,
                    PersonId = person.Id,
                }
            );
        await db.SaveChangesAsync(ct);
        return person;
    }

    /// <summary>
    /// Gives a new login to a member: creates the person and the link together. A name that already belongs to someone is refused,
    /// because a login reaches the records of the person it is linked to, unless <paramref name="linkExisting"/> says it is them.
    /// Running it again with the same login and name does nothing.
    /// </summary>
    /// <param name="login">The issuer-qualified login.</param>
    /// <param name="name">The person's name.</param>
    /// <param name="linkExisting">True to give the login to the person who already has exactly this name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The person the login is linked to.</returns>
    /// <exception cref="ArgumentException">The login or name is blank.</exception>
    /// <exception cref="InvalidOperationException">The name is taken, or the login belongs to someone else. Nothing is changed.</exception>
    public async Task<DataSubject> OnboardMemberAsync(
        string login,
        string name,
        bool linkExisting = false,
        CancellationToken ct = default
    )
    {
        name = RequireName(name);
        if (string.IsNullOrWhiteSpace(login))
            throw new ArgumentException("A login is required. Pass the issuer-qualified Auth0 login.");
        var namesakes = await NamesakesAsync(name, ct);
        var person = namesakes.FirstOrDefault(s => s.DisplayName == name);
        var account = await db.PersonAccounts.FirstOrDefaultAsync(a => a.Login == login, ct);
        if (account is not null)
            return person is not null && account.PersonId == person.Id
                ? person
                : throw new InvalidOperationException(
                    "That login is already linked to a person with a different name. Use that person's name, or remove their access with --remove-member first. Nothing was changed."
                );
        if (person is null)
        {
            if (namesakes.Count > 0)
                throw new InvalidOperationException(
                    "A person in the household has this name in different letter case. For the same person, use the name exactly as it is stored and confirm with --link-existing-person; for someone else, choose a different name. Nothing was changed."
                );
            person = new DataSubject { Kind = DataSubjectKind.Person, DisplayName = name };
            db.DataSubjects.Add(person);
        }
        else if (!linkExisting)
            throw new InvalidOperationException(
                "A person with this name is already in the household, and a login reaches the records of the person it is linked to. For someone else, choose a different name. If it really is the same person, confirm with -LinkExistingPerson (scripts/add-household-member.ps1) or --link-existing-person. Nothing was changed."
            );
        db.PersonAccounts.Add(new PersonAccount { Login = login, PersonId = person.Id });
        await db.SaveChangesAsync(ct);
        return person;
    }

    /// <summary>
    /// Ends a member's access: removes their login links and revokes every active share given to them or covering their records.
    /// The person and their records stay. Running it again does nothing.
    /// </summary>
    /// <param name="name">The person's name, exactly as stored.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>How many login links, access grants and goal shares were ended.</returns>
    /// <exception cref="InvalidOperationException">Nobody has that name.</exception>
    public async Task<(int Logins, int Grants, int GoalShares)> RemoveMemberAsync(
        string name,
        CancellationToken ct = default
    )
    {
        var id = (await FindPersonAsync(RequireName(name), ct)).Id;
        var now = DateTimeOffset.UtcNow;
        var accounts = await db.PersonAccounts.Where(a => a.PersonId == id).ToListAsync(ct);
        db.PersonAccounts.RemoveRange(accounts);
        var grants = await db
            .AccessGrants.Where(g => g.RevokedAt == null && (g.SubjectId == id || g.GranteeId == id))
            .ToListAsync(ct);
        foreach (var grant in grants)
        {
            grant.RevokedAt = now;
            HouseholdAccess.RecordGrantEvent(db, grant, "revoked", null);
        }
        var shares = await db
            .GoalShares.Where(s =>
                s.RevokedAt == null
                && (s.GranteePersonId == id || db.Goals.Any(g => g.Id == s.GoalId && g.OwnerPersonId == id))
            )
            .ToListAsync(ct);
        foreach (var share in shares)
            share.RevokedAt = now;
        await db.SaveChangesAsync(ct);
        return (accounts.Count, grants.Count, shares.Count);
    }

    /// <summary>
    /// Records an open-ended guardianship from today. One that already covers today or later is kept and widened instead, because two
    /// ranges for the same pair may not overlap.
    /// </summary>
    public async Task<(DataSubject Guardian, DataSubject Child)> AddGuardianAsync(
        string guardianName,
        string childName,
        CancellationToken ct = default
    )
    {
        var guardian = await FindPersonAsync(guardianName, ct);
        var child = await FindPersonAsync(childName, ct);
        var today = clock.Today();
        var current = await db
            .Guardianships.Where(g =>
                g.GuardianId == guardian.Id
                && g.ChildId == child.Id
                && (g.EndsOn == null || g.EndsOn >= today && g.EndsOn >= g.StartsOn)
            )
            .OrderBy(g => g.StartsOn)
            .ToListAsync(ct);
        if (current.Count == 0)
            db.Guardianships.Add(
                new Guardianship
                {
                    GuardianId = guardian.Id,
                    ChildId = child.Id,
                    StartsOn = today,
                }
            );
        else
        {
            current[0].StartsOn = current[0].StartsOn < today ? current[0].StartsOn : today;
            current[0].EndsOn = null;
            db.Guardianships.RemoveRange(current.Skip(1));
        }
        await db.SaveChangesAsync(ct);
        return (guardian, child);
    }

    // The database treats names that differ only in letter case or surrounding space as the same one.
    private Task<List<DataSubject>> NamesakesAsync(string name, CancellationToken ct)
    {
        var lower = name.ToLowerInvariant();
        return db
            .DataSubjects.Where(s => s.Kind == DataSubjectKind.Person && s.DisplayName.Trim().ToLower() == lower)
            .ToListAsync(ct);
    }

    private async Task<DataSubject> FindPersonAsync(string name, CancellationToken ct) =>
        await db.DataSubjects.FirstOrDefaultAsync(
            s => s.Kind == DataSubjectKind.Person && s.DisplayName == name,
            ct
        )
        ?? throw new InvalidOperationException(
            $"No person named '{name}'. Add them first with --add-person."
        );

    private static string RequireName(string name) =>
        name?.Trim() is { Length: > 0 } n ? n : throw new ArgumentException(
            "The person's name is blank. Give a name of at least one character and retry."
        );
}
