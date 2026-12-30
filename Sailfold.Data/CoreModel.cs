using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>
/// The mapping of the tables <see cref="CoreDbContext">CoreDbContext</see> owns: the shared <c>core</c> schema and the
/// platform schemas of <see cref="DatabaseSchemas">DatabaseSchemas</see>. Lens contexts
/// include it with <c>excludeFromMigrations</c> so they can declare foreign keys to it
/// without generating its tables.
/// </summary>
public static class CoreModel
{
    /// <summary>The database schema that holds the shared tables.</summary>
    public const string Schema = DatabaseSchemas.Core;

    /// <summary>Maps the shared <c>core</c> tables.</summary>
    /// <param name="b">The model being built.</param>
    /// <param name="excludeFromMigrations">True when another context owns the migrations for these tables.</param>
    public static void Configure(ModelBuilder b, bool excludeFromMigrations)
    {
        AttachmentModel.Configure(b, excludeFromMigrations);
        b.Entity<Household>(e =>
        {
            e.ToTable("household", Schema, t =>
            {
                if (excludeFromMigrations)
                    t.ExcludeFromMigrations();
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
        });

        b.Entity<DataSubject>(e =>
        {
            e.ToTable("data_subject", Schema, t =>
            {
                if (excludeFromMigrations)
                    t.ExcludeFromMigrations();
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DisplayName).IsRequired().HasMaxLength(200);
            e.HasIndex(x => new
                {
                    x.Kind,
                    x.DisplayName,
                })
                .IsUnique();
        });

        b.Entity<SourceDocument>(e =>
        {
            e.ToTable("source_document", Schema, t =>
            {
                if (excludeFromMigrations)
                    t.ExcludeFromMigrations();
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Domain).IsRequired().HasMaxLength(50);
            e.Property(x => x.FileName).IsRequired().HasMaxLength(500);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
            e.Property(x => x.StoragePath).IsRequired().HasMaxLength(1000);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.Sha256).IsUnique();
        });

        b.Entity<CareReminder>(e =>
        {
            e.ToTable("care_reminder", Schema, t =>
            {
                if (excludeFromMigrations)
                    t.ExcludeFromMigrations();
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Domain).IsRequired().HasMaxLength(30);
            e.Property(x => x.EventKey).IsRequired().HasMaxLength(500);
            e.Property(x => x.ItemKind).IsRequired().HasMaxLength(40);
            e.Property(x => x.ItemDisplay).IsRequired().HasMaxLength(500);
            e.Property(x => x.DueDateIsManual).IsRequired().HasDefaultValue(false);
            e.Property(x => x.Status)
                .IsRequired()
                .HasMaxLength(20)
                .HasDefaultValue(CareReminder.Active);
            e.HasIndex(x => new
                {
                    x.Domain,
                    x.EventKey,
                })
                .IsUnique();
            e.HasIndex(x => new
            {
                x.Domain,
                x.SubjectId,
                x.DueOn,
            });
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        if (!excludeFromMigrations)
        {
            b.Entity<FactClaim>(e =>
            {
                e.ToTable("fact_claim", Schema);
                e.HasKey(x => x.Id);
                e.Property(x => x.Lens).IsRequired().HasMaxLength(50);
                e.Property(x => x.FactKey).IsRequired().HasMaxLength(500);
                e.Property(x => x.Value).IsRequired().HasColumnType("jsonb");
                e.Property(x => x.SourceKind).IsRequired().HasMaxLength(30);
                e.Property(x => x.ClaimType).IsRequired().HasMaxLength(30);
                e.Property(x => x.ClaimStatus).IsRequired().HasMaxLength(20);
                e.Property(x => x.Source).IsRequired().HasMaxLength(500);
                e.HasIndex(x => new
                {
                    x.SubjectId,
                    x.Lens,
                    x.FactKey,
                    x.AssertedAt,
                });
                e.HasIndex(x => new
                    {
                        x.SubjectId,
                        x.Lens,
                        x.FactKey,
                    })
                    .IsUnique()
                    .HasFilter("is_effective");
                e.HasIndex(x => x.ActorSubjectId);
                e.HasIndex(x => x.SupersedesId);
                e.HasIndex(x => x.SourceDocumentId);
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.SubjectId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.ActorSubjectId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<SourceDocument>()
                    .WithMany()
                    .HasForeignKey(x => x.SourceDocumentId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<FactClaim>()
                    .WithMany()
                    .HasForeignKey(x => x.SupersedesId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<FactConflict>(e =>
            {
                e.ToTable("fact_conflict", Schema);
                e.HasKey(x => x.Id);
                e.Property(x => x.Lens).IsRequired().HasMaxLength(50);
                e.Property(x => x.FactKey).IsRequired().HasMaxLength(500);
                e.Property(x => x.Resolution).HasMaxLength(30);
                e.HasIndex(x => new
                {
                    x.SubjectId,
                    x.Lens,
                    x.FactKey,
                    x.ResolvedAt,
                });
                e.HasIndex(x => x.ExistingClaimId);
                e.HasIndex(x => x.IncomingClaimId);
                e.HasIndex(x => x.ResolvedClaimId);
                e.HasIndex(x => x.ResolvedBy);
                e.HasOne<FactClaim>()
                    .WithMany()
                    .HasForeignKey(x => x.ExistingClaimId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<FactClaim>()
                    .WithMany()
                    .HasForeignKey(x => x.IncomingClaimId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<FactClaim>()
                    .WithMany()
                    .HasForeignKey(x => x.ResolvedClaimId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.SubjectId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.ResolvedBy)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<ConnectedMailbox>(e =>
            {
                e.ToTable("mailbox", DatabaseSchemas.Mail);
                e.HasKey(x => x.Id);
                e.Property(x => x.Alias).IsRequired().HasMaxLength(40);
                e.Property(x => x.TokenSecretId).IsRequired().HasMaxLength(100);
                // Aliases are stored in lower case, so these keep one name per owner and one shared mailbox per name.
                e.HasIndex(x => new
                    {
                        x.OwnerPersonId,
                        x.Alias,
                    })
                    .IsUnique();
                e.HasIndex(x => x.Alias)
                    .IsUnique()
                    .HasFilter("is_shared");
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.OwnerPersonId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<WatchListEntry>(e =>
            {
                e.ToTable("watch_list_entry", DatabaseSchemas.Media);
                e.HasKey(x => x.Id);
                e.Property(x => x.Title).IsRequired().HasMaxLength(200);
                e.Property(x => x.TitleKey).IsRequired().HasMaxLength(200);
                e.Property(x => x.Kind).IsRequired().HasMaxLength(10);
                // One entry per title, kind and year (no year counts as a year of its own).
                e.HasIndex(x => new
                    {
                        x.TitleKey,
                        x.Kind,
                        x.Year,
                    })
                    .IsUnique()
                    .AreNullsDistinct(false);
                e.HasIndex(x => x.AddedByPersonId);
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.AddedByPersonId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<ConnectedService>(e =>
            {
                e.ToTable("connected_service", DatabaseSchemas.Integrations);
                e.HasKey(x => x.Id);
                e.Property(x => x.Name).IsRequired().HasMaxLength(ConnectedServiceStore.MaxName);
                e.Property(x => x.NameKey).IsRequired().HasMaxLength(ConnectedServiceStore.MaxName);
                e.Property(x => x.Subtitle).HasMaxLength(ConnectedServiceStore.MaxSubtitle);
                e.Property(x => x.Url).HasMaxLength(ConnectedServiceStore.MaxUrl);
                e.Property(x => x.IconKey).IsRequired().HasMaxLength(30);
                e.HasIndex(x => x.NameKey).IsUnique();
            });
            b.Entity<InboundWebhook>(e =>
            {
                e.ToTable("inbound_webhook", DatabaseSchemas.Integrations);
                e.HasKey(x => x.Id);
                e.Property(x => x.TokenHash).IsRequired();
                e.Property(x => x.SecretHash).IsRequired();
                e.HasIndex(x => x.TokenHash).IsUnique();
            });
            b.Entity<InboundEvent>(e =>
            {
                e.ToTable("inbound_event", DatabaseSchemas.Integrations);
                e.HasKey(x => x.Id);
                e.Property(x => x.DeliveryId).IsRequired().HasMaxLength(InboundWebhookStore.MaxDeliveryId);
                e.Property(x => x.Type).IsRequired().HasMaxLength(40);
                e.Property(x => x.Title).IsRequired().HasMaxLength(InboundWebhookStore.MaxTitle);
                e.Property(x => x.Detail).HasMaxLength(InboundWebhookStore.MaxDetail);
                e.Property(x => x.Url).HasMaxLength(InboundWebhookStore.MaxUrl);
                e.HasIndex(x => x.DeliveryId).IsUnique();
                e.HasIndex(x => x.ReceivedAt);
            });
            b.Entity<NamedLocation>(e =>
            {
                e.ToTable("location", DatabaseSchemas.Weather);
                e.HasKey(x => x.Id);
                e.Property(x => x.Name).IsRequired().HasMaxLength(40);
                // Names are stored in lower case, so these keep one name per owner and one shared location per name.
                e.HasIndex(x => new
                    {
                        x.OwnerPersonId,
                        x.Name,
                    })
                    .IsUnique();
                e.HasIndex(x => x.Name)
                    .IsUnique()
                    .HasFilter("is_shared");
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.OwnerPersonId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<Commitment>(e =>
            {
                e.ToTable("commitment", DatabaseSchemas.Commitments);
                e.HasKey(x => x.Id);
                e.Property(x => x.Title).IsRequired().HasMaxLength(200);
                e.Property(x => x.TitleKey).IsRequired().HasMaxLength(200);
                e.Property(x => x.Status).IsRequired().HasMaxLength(20);
                e.Property(x => x.Visibility).IsRequired().HasMaxLength(20);
                e.Property(x => x.Version).IsRowVersion();
                // One open commitment per owner, title and due date (no date counts as a date of its own).
                e.HasIndex(x => new
                    {
                        x.OwnerPersonId,
                        x.TitleKey,
                        x.DueOn,
                    })
                    .IsUnique()
                    .AreNullsDistinct(false)
                    .HasFilter("status = 'open'");
                e.HasIndex(x => x.OwnerPersonId);
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.OwnerPersonId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<CommitmentEvent>(e =>
            {
                e.ToTable("event", DatabaseSchemas.Commitments);
                e.HasKey(x => x.Id);
                e.Property(x => x.Action).IsRequired().HasMaxLength(30);
                e.Property(x => x.Visibility).IsRequired().HasMaxLength(20);
                e.HasIndex(x => new { x.CommitmentId, x.At });
                e.HasIndex(x => x.ActorPersonId);
                e.HasOne<Commitment>()
                    .WithMany()
                    .HasForeignKey(x => x.CommitmentId)
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.ActorPersonId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<CallRecording>(e =>
            {
                e.ToTable("recording", DatabaseSchemas.Calls);
                e.HasKey(x => x.Id);
                e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
                e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
                e.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
                e.Property(x => x.StoragePath).IsRequired().HasMaxLength(1000);
                e.Property(x => x.Counterparty).HasMaxLength(200);
                e.Property(x => x.Direction).IsRequired().HasMaxLength(20);
                e.Property(x => x.CapturedHow).IsRequired().HasMaxLength(30);
                e.Property(x => x.Source).HasMaxLength(200);
                e.Property(x => x.ConsentNote).IsRequired().HasMaxLength(500);
                e.Property(x => x.Notes).HasMaxLength(2000);
                e.Property(x => x.ImportedBy).IsRequired().HasMaxLength(400);
                e.HasIndex(x => x.Sha256).IsUnique();
                e.HasIndex(x => new { x.SubjectId, x.CalledAt });
                e.HasOne<DataSubject>()
                    .WithMany()
                    .HasForeignKey(x => x.SubjectId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<RecordingTranscript>(e =>
            {
                e.ToTable("transcript", DatabaseSchemas.Calls);
                e.HasKey(x => x.RecordingId);
                e.Property(x => x.Text).IsRequired().HasMaxLength(24_000);
                e.Property(x => x.EngineVersion).IsRequired().HasMaxLength(80);
                e.Property(x => x.Model).IsRequired().HasMaxLength(120);
                e.Property(x => x.Language).HasMaxLength(16);
                e.Ignore(x => x.MachineGenerated);
                e.HasOne<CallRecording>()
                    .WithOne()
                    .HasForeignKey<RecordingTranscript>(x => x.RecordingId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
            b.Entity<CallRecordingAuditEntry>(e =>
            {
                e.ToTable("audit", DatabaseSchemas.Calls);
                e.HasKey(x => x.Id);
                e.Property(x => x.Action).IsRequired().HasMaxLength(20);
                e.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
                e.Property(x => x.Actor).IsRequired().HasMaxLength(400);
                e.Property(x => x.Origin).IsRequired().HasMaxLength(20);
                e.Property(x => x.RequestId).IsRequired().HasMaxLength(100);
                e.HasIndex(x => x.RecordingId);
                e.HasIndex(x => x.SubjectId);
            });
        }
    }
}

/// <summary>The context that owns the shared <c>core</c> schema and its migrations.</summary>
public class CoreDbContext(DbContextOptions<CoreDbContext> options) : DbContext(options)
{
    /// <summary>The household.</summary>
    public DbSet<Household> Households => Set<Household>();
    /// <summary>The people, pets and household that records are about.</summary>
    public DbSet<DataSubject> DataSubjects => Set<DataSubject>();
    /// <summary>Imported documents.</summary>
    public DbSet<SourceDocument> SourceDocuments => Set<SourceDocument>();
    /// <summary>Statements of fact taken from sources.</summary>
    public DbSet<FactClaim> FactClaims => Set<FactClaim>();
    /// <summary>Disagreements between fact claims.</summary>
    public DbSet<FactConflict> FactConflicts => Set<FactConflict>();
    /// <summary>Logins mapped to people.</summary>
    public DbSet<PersonAccount> PersonAccounts => Set<PersonAccount>();
    /// <summary>Guardian and child relationships.</summary>
    public DbSet<Guardianship> Guardianships => Set<Guardianship>();
    /// <summary>Access one person has given another to a subject's records.</summary>
    public DbSet<AccessGrant> AccessGrants => Set<AccessGrant>();
    /// <summary>The history of grant changes.</summary>
    public DbSet<GrantEvent> GrantEvents => Set<GrantEvent>();
    /// <summary>Who accessed which records.</summary>
    public DbSet<AccessLogEntry> AccessLog => Set<AccessLogEntry>();

    /// <summary>Gets the photos attached to records.</summary>
    public DbSet<Attachment> Attachments => Set<Attachment>();

    /// <summary>Gets the append-only history of attachments.</summary>
    public DbSet<AttachmentAuditEntry> AttachmentAudit => Set<AttachmentAuditEntry>();

    /// <summary>Gets shared reminders for scheduled care events.</summary>
    public DbSet<CareReminder> CareReminders => Set<CareReminder>();
    /// <summary>Stored call recordings.</summary>
    public DbSet<CallRecording> CallRecordings => Set<CallRecording>();
    /// <summary>The audit trail for call recordings.</summary>
    public DbSet<CallRecordingAuditEntry> CallRecordingAudit => Set<CallRecordingAuditEntry>();

    /// <summary>Gets the household watch list.</summary>
    public DbSet<WatchListEntry> WatchList => Set<WatchListEntry>();

    /// <summary>Gets the other apps in the household's launcher.</summary>
    public DbSet<ConnectedService> ConnectedServices => Set<ConnectedService>();

    /// <summary>Gets the household's inbound webhook.</summary>
    public DbSet<InboundWebhook> InboundWebhooks => Set<InboundWebhook>();

    /// <summary>Gets the events other apps pushed to the household.</summary>
    public DbSet<InboundEvent> InboundEvents => Set<InboundEvent>();

    /// <summary>Gets the connected Google mailboxes.</summary>
    public DbSet<ConnectedMailbox> ConnectedMailboxes => Set<ConnectedMailbox>();

    /// <summary>Gets the places people chose for weather.</summary>
    public DbSet<NamedLocation> NamedLocations => Set<NamedLocation>();

    /// <summary>Gets household commitments.</summary>
    public DbSet<Commitment> Commitments => Set<Commitment>();

    /// <summary>Gets the append-only history of household commitments.</summary>
    public DbSet<CommitmentEvent> CommitmentEvents => Set<CommitmentEvent>();

    /// <summary>Gets prepared and consumed server-owned action proposals.</summary>
    public DbSet<ConfirmedActionProposal> ConfirmedActionProposals =>
        Set<ConfirmedActionProposal>();

    /// <summary>Gets personal goals and habits.</summary>
    public DbSet<Goal> Goals => Set<Goal>();

    /// <summary>Gets the paused spans of goals.</summary>
    public DbSet<GoalPause> GoalPauses => Set<GoalPause>();

    /// <summary>Gets goal check-ins, including superseded ones.</summary>
    public DbSet<GoalCheckIn> GoalCheckIns => Set<GoalCheckIn>();

    /// <summary>Gets the read shares of goals.</summary>
    public DbSet<GoalShare> GoalShares => Set<GoalShare>();

    /// <summary>Gets derived local transcripts linked to call recordings.</summary>
    public DbSet<RecordingTranscript> RecordingTranscripts => Set<RecordingTranscript>();

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        CoreModel.Configure(modelBuilder, excludeFromMigrations: false);
        AccessModel.Configure(modelBuilder, excludeFromMigrations: false);
        GoalsModel.Configure(modelBuilder);
        modelBuilder.Entity<ConfirmedActionProposal>(entity =>
        {
            entity.ToTable("confirmed_action_proposal", DatabaseSchemas.Mobile);
            entity.Property(proposal => proposal.Action).HasMaxLength(80);
            entity.Property(proposal => proposal.Hash).HasMaxLength(64);
            entity.Property(proposal => proposal.ReviewPayload).HasColumnType("jsonb");
            entity.Property(proposal => proposal.Outcome).HasMaxLength(32);
        });
        DatabaseNaming.Apply(modelBuilder);
    }
}
