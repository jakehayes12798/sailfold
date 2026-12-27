using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>
/// One person's goal or habit: a measurable target per day, week or month. It is private to its owner (and the owner's active
/// guardians) until shared with named people through <see cref="GoalShare">GoalShare</see>. The definition is not edited after
/// creation, so past progress stays reproducible.
/// </summary>
public sealed class Goal
{
    /// <summary>Progress is measured per calendar day.</summary>
    public const string Daily = "daily";

    /// <summary>Progress is measured per week, Monday to Sunday.</summary>
    public const string Weekly = "weekly";

    /// <summary>Progress is measured per calendar month.</summary>
    public const string Monthly = "monthly";

    /// <summary>The weekday mask for every day; bit 0 is Sunday, matching <see cref="DayOfWeek">DayOfWeek</see>.</summary>
    public const int EveryDay = 0b111_1111;

    /// <summary>Gets or sets the goal id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the household id.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the person whose goal this is.</summary>
    public Guid OwnerPersonId { get; set; }

    /// <summary>Gets or sets the name the person gave it.</summary>
    public string Title { get; set; } = "";

    /// <summary>Gets or sets the lower-case title, which keeps one unarchived goal per name and owner.</summary>
    public string TitleKey { get; set; } = "";

    /// <summary>Gets or sets the amount to reach in each period.</summary>
    public decimal Target { get; set; }

    /// <summary>Gets or sets what the amount counts, such as <c>pages</c>.</summary>
    public string Unit { get; set; } = "";

    /// <summary>Gets or sets the period: daily, weekly or monthly.</summary>
    public string Period { get; set; } = Daily;

    /// <summary>Gets or sets the scheduled weekdays of a daily goal as a bit mask; other periods use <see cref="EveryDay">EveryDay</see>.</summary>
    public int Weekdays { get; set; } = EveryDay;

    /// <summary>Gets or sets the IANA time zone that decides which day a moment belongs to.</summary>
    public string TimeZone { get; set; } = "";

    /// <summary>Gets or sets the first day of the goal.</summary>
    public DateOnly StartsOn { get; set; }

    /// <summary>Gets or sets the last day of the goal, or null when it has none.</summary>
    public DateOnly? EndsOn { get; set; }

    /// <summary>Gets or sets the day the goal was archived; that day and later are not counted.</summary>
    public DateOnly? ArchivedOn { get; set; }

    /// <summary>Gets or sets when the goal was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the login that created it.</summary>
    public string CreatedBy { get; set; } = "";
}

/// <summary>A span of days in which a goal is paused and nothing is counted as missed.</summary>
public sealed class GoalPause
{
    /// <summary>Gets or sets the pause id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the household id.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the paused goal.</summary>
    public Guid GoalId { get; set; }

    /// <summary>Gets or sets the first paused day.</summary>
    public DateOnly StartsOn { get; set; }

    /// <summary>Gets or sets the last paused day, or null while the pause is open. A value before <see cref="StartsOn">StartsOn</see> covers nothing.</summary>
    public DateOnly? EndsOn { get; set; }
}

/// <summary>
/// One check-in as entered. It is never overwritten: a correction adds a new row that names the one it supersedes, so the history
/// shows what was recorded, by whom and when.
/// </summary>
public sealed class GoalCheckIn
{
    /// <summary>Gets or sets the check-in id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the household id.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the goal it belongs to.</summary>
    public Guid GoalId { get; set; }

    /// <summary>Gets or sets the day, in the goal's time zone, the activity happened.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Gets or sets the amount, in the goal's unit. Zero records that nothing was done.</summary>
    public decimal Amount { get; set; }

    /// <summary>Gets or sets a private note, shown only to the owner and their guardians.</summary>
    public string? Note { get; set; }

    /// <summary>
    /// Gets or sets where an accepted suggestion came from, such as <c>app-usage:com.example.reader</c>; null when the person
    /// entered the amount themselves. Shown only to the owner and their guardians.
    /// </summary>
    public string? Evidence { get; set; }

    /// <summary>Gets or sets when the row was entered.</summary>
    public DateTimeOffset RecordedAt { get; set; }

    /// <summary>Gets or sets the login that entered it.</summary>
    public string RecordedBy { get; set; } = "";

    /// <summary>Gets or sets the earlier check-in this row corrects, if any.</summary>
    public Guid? SupersedesId { get; set; }

    /// <summary>Gets or sets whether a later row corrected this one, so it no longer counts.</summary>
    public bool IsSuperseded { get; set; }

    /// <summary>Gets or sets whether this row withdraws the check-in it supersedes.</summary>
    public bool IsRemoval { get; set; }
}

/// <summary>Read access to one goal that its owner or guardian gave another person. Notes are never shared.</summary>
public sealed class GoalShare
{
    /// <summary>Gets or sets the share id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the household id.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>Gets or sets the shared goal.</summary>
    public Guid GoalId { get; set; }

    /// <summary>Gets or sets the person who may read it.</summary>
    public Guid GranteePersonId { get; set; }

    /// <summary>Gets or sets when it was shared.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the person who shared it.</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>Gets or sets when the share was revoked, or null while it is active.</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Gets or sets the person who revoked it.</summary>
    public Guid? RevokedBy { get; set; }
}

/// <summary>Mapping of the Goals Lens tables in the shared <c>core</c> schema (ADR-0002: domain-owned models, central storage).</summary>
public static class GoalsModel
{
    /// <summary>Configures the goal tables.</summary>
    /// <param name="b">The model builder.</param>
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Goal>(e =>
        {
            e.ToTable("goal", CoreModel.Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).IsRequired().HasMaxLength(200);
            e.Property(x => x.TitleKey).IsRequired().HasMaxLength(200);
            e.Property(x => x.Target).HasPrecision(18, 4);
            e.Property(x => x.Unit).IsRequired().HasMaxLength(40);
            e.Property(x => x.Period).IsRequired().HasMaxLength(10);
            e.Property(x => x.TimeZone).IsRequired().HasMaxLength(100);
            e.Property(x => x.CreatedBy).IsRequired().HasMaxLength(400);
            e.HasIndex(x => new
                {
                    x.HouseholdId,
                    x.OwnerPersonId,
                    x.TitleKey,
                })
                .IsUnique()
                .HasFilter("\"ArchivedOn\" IS NULL");
            e.HasIndex(x => x.OwnerPersonId);
            e.HasOne<Household>()
                .WithMany()
                .HasForeignKey(x => x.HouseholdId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.OwnerPersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<GoalPause>(e =>
        {
            e.ToTable("goal_pause", CoreModel.Schema);
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.GoalId);
            e.HasOne<Goal>()
                .WithMany()
                .HasForeignKey(x => x.GoalId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<GoalCheckIn>(e =>
        {
            e.ToTable("goal_check_in", CoreModel.Schema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasPrecision(18, 4);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Evidence).HasMaxLength(300);
            e.Property(x => x.RecordedBy).IsRequired().HasMaxLength(400);
            e.HasIndex(x => new { x.GoalId, x.Date });
            // A suggestion from one source is accepted once per day, also when two requests arrive together.
            e.HasIndex(x => new
                {
                    x.GoalId,
                    x.Date,
                    x.Evidence,
                })
                .IsUnique()
                .HasFilter("\"Evidence\" IS NOT NULL AND NOT \"IsSuperseded\" AND NOT \"IsRemoval\"");
            // A check-in is corrected once; a second, concurrent correction of the same row fails.
            e.HasIndex(x => x.SupersedesId).IsUnique();
            e.HasOne<Goal>()
                .WithMany()
                .HasForeignKey(x => x.GoalId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<GoalCheckIn>()
                .WithMany()
                .HasForeignKey(x => x.SupersedesId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<GoalShare>(e =>
        {
            e.ToTable("goal_share", CoreModel.Schema);
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.GoalId, x.GranteePersonId })
                .IsUnique()
                .HasFilter("\"RevokedAt\" IS NULL");
            e.HasIndex(x => x.GranteePersonId);
            e.HasOne<Goal>()
                .WithMany()
                .HasForeignKey(x => x.GoalId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.GranteePersonId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
