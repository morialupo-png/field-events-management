using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FieldEvents.Infrastructure.Persistence.Configurations;

internal sealed class FieldEventConfiguration : IEntityTypeConfiguration<FieldEvent>
{
    public void Configure(EntityTypeBuilder<FieldEvent> b)
    {
        b.ToTable("Events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever(); // ids are created in the domain
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
        b.Property(x => x.ExternalId).HasMaxLength(100);
        b.Property(x => x.ConcurrencyStamp).IsConcurrencyToken();

        // Idempotency guarantee at the DB level (last line of defence against duplicate ingestion).
        b.HasIndex(x => x.IngestionId).IsUnique();
        // Second line of defence: the same source event (SourceId + ExternalId) is stored once even if it
        // arrives with a new IngestionId (e.g. the Agent's local disk was lost and the source re-sent it).
        b.HasIndex(x => new { x.SourceId, x.ExternalId }).IsUnique().HasFilter("[ExternalId] IS NOT NULL");
        // Dashboard queries: "all active" and "my events".
        b.HasIndex(x => x.Status);
        b.HasIndex(x => new { x.AssignedTechnicianId, x.Status });

        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AssignedTechnicianId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.History).WithOne().HasForeignKey(h => h.EventId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Comments).WithOne().HasForeignKey(c => c.EventId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.History).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(x => x.Comments).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Ignore(x => x.IsTerminal);
    }
}

internal sealed class EventStatusChangeConfiguration : IEntityTypeConfiguration<EventStatusChange>
{
    public void Configure(EntityTypeBuilder<EventStatusChange> b)
    {
        b.ToTable("EventStatusHistory");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever(); // ids are created in the domain
        b.Property(x => x.Note).HasMaxLength(1000);
        b.HasIndex(x => new { x.EventId, x.ChangedAt });
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EventCommentConfiguration : IEntityTypeConfiguration<EventComment>
{
    public void Configure(EntityTypeBuilder<EventComment> b)
    {
        b.ToTable("EventComments");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever(); // ids are created in the domain
        b.Property(x => x.Text).HasMaxLength(2000).IsRequired();
        b.HasIndex(x => new { x.EventId, x.CreatedAt });
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.ToTable("Users");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever(); // ids are created in the domain
        b.Property(x => x.UserName).HasMaxLength(100).IsRequired();
        b.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        b.Property(x => x.PasswordHash).HasMaxLength(500);
        b.HasIndex(x => x.UserName).IsUnique();
        b.HasIndex(x => x.Role);
    }
}

internal sealed class PushSubscriptionConfiguration : IEntityTypeConfiguration<PushSubscription>
{
    public void Configure(EntityTypeBuilder<PushSubscription> b)
    {
        b.ToTable("PushSubscriptions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever(); // ids are created in the domain
        b.Property(x => x.Endpoint).HasMaxLength(800).IsRequired();
        b.Property(x => x.P256dh).HasMaxLength(200).IsRequired();
        b.Property(x => x.Auth).HasMaxLength(100).IsRequired();
        b.HasIndex(x => x.Endpoint).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
