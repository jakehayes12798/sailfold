using Microsoft.EntityFrameworkCore;

namespace Sailfold.Data;

/// <summary>GuardianEye's own copy of a photo a member attached to a record or directly to a subject (ADR-0012).</summary>
public sealed class Attachment
{
    /// <summary>The attachment's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The owning household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The person or pet the record is about.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>The Lens that owns the record, such as <c>pets</c>.</summary>
    public string Domain { get; set; } = "";

    /// <summary>What it is attached to, such as <c>pet</c> or <c>visit</c>.</summary>
    public string RecordKind { get; set; } = "";

    /// <summary>The id of that record; for a direct attachment, the subject's own id.</summary>
    public Guid RecordId { get; set; }

    /// <summary>The file name the member uploaded.</summary>
    public string FileName { get; set; } = "";

    /// <summary>The media type, read from the file's own content.</summary>
    public string ContentType { get; set; } = "";

    /// <summary>SHA-256 of the unencrypted bytes, lower-case hex.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>Size of the unencrypted file.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Path of the encrypted copy, relative to the attachment folder.</summary>
    public string StoragePath { get; set; } = "";

    /// <summary>The member's caption, if any.</summary>
    public string? Caption { get; set; }

    /// <summary>When it was attached.</summary>
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>The login that attached it.</summary>
    public string AddedBy { get; set; } = "";
}

/// <summary>An append-only record that an attachment was added, viewed, captioned, moved or removed.</summary>
public sealed class AttachmentAuditEntry
{
    /// <summary>The entry's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>When it happened.</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>The owning household.</summary>
    public Guid HouseholdId { get; set; }

    /// <summary>The attachment.</summary>
    public Guid AttachmentId { get; set; }

    /// <summary>The person or pet it was about.</summary>
    public Guid SubjectId { get; set; }

    /// <summary><c>added</c>, <c>viewed</c>, <c>captioned</c>, <c>moved</c> or <c>removed</c>.</summary>
    public string Action { get; set; } = "";

    /// <summary>SHA-256 of the file.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>The caller's linked person, if any.</summary>
    public Guid? CallerPersonId { get; set; }

    /// <summary>The caller's login.</summary>
    public string Actor { get; set; } = "";

    /// <summary>Where the call came from.</summary>
    public string Origin { get; set; } = "";

    /// <summary>The request it was part of.</summary>
    public string RequestId { get; set; } = "";
}

/// <summary>Maps the attachment tables of the <c>core</c> schema.</summary>
public static class AttachmentModel
{
    /// <summary>Adds the attachment entities to a context's model.</summary>
    /// <param name="b">The model builder.</param>
    /// <param name="excludeFromMigrations">True in a Lens context, which does not own the tables.</param>
    public static void Configure(ModelBuilder b, bool excludeFromMigrations)
    {
        b.Entity<Attachment>(e =>
        {
            e.ToTable("attachment", CoreModel.Schema, t =>
            {
                if (excludeFromMigrations)
                    t.ExcludeFromMigrations();
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Domain).IsRequired().HasMaxLength(50);
            e.Property(x => x.RecordKind).IsRequired().HasMaxLength(30);
            e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
            e.Property(x => x.StoragePath).IsRequired().HasMaxLength(200);
            e.Property(x => x.Caption).HasMaxLength(AttachmentStore.MaxCaption);
            e.Property(x => x.AddedBy).IsRequired().HasMaxLength(400);
            // The same photo on the same record is stored once, however often the upload is retried.
            e.HasIndex(x => new
                {
                    x.HouseholdId,
                    x.RecordKind,
                    x.RecordId,
                    x.Sha256,
                })
                .IsUnique();
            e.HasIndex(x => x.SubjectId);
            e.HasIndex(x => x.Sha256);
            e.HasOne<Household>()
                .WithMany()
                .HasForeignKey(x => x.HouseholdId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DataSubject>()
                .WithMany()
                .HasForeignKey(x => x.SubjectId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AttachmentAuditEntry>(e =>
        {
            e.ToTable("attachment_audit", CoreModel.Schema, t =>
            {
                if (excludeFromMigrations)
                    t.ExcludeFromMigrations();
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).IsRequired().HasMaxLength(20);
            e.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
            e.Property(x => x.Actor).IsRequired().HasMaxLength(400);
            e.Property(x => x.Origin).IsRequired().HasMaxLength(20);
            e.Property(x => x.RequestId).IsRequired().HasMaxLength(100);
            e.HasIndex(x => x.AttachmentId);
            e.HasIndex(x => x.SubjectId);
            e.HasIndex(x => x.HouseholdId);
            e.HasOne<Household>()
                .WithMany()
                .HasForeignKey(x => x.HouseholdId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
