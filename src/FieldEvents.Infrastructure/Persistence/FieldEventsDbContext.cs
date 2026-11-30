using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FieldEvents.Infrastructure.Persistence;

public sealed class FieldEventsDbContext(DbContextOptions<FieldEventsDbContext> options) : DbContext(options)
{
    public DbSet<FieldEvent> Events => Set<FieldEvent>();
    public DbSet<EventStatusChange> EventStatusHistory => Set<EventStatusChange>();
    public DbSet<EventComment> EventComments => Set<EventComment>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FieldEventsDbContext).Assembly);

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        // Enums stored as readable strings: DBAs/BI can query the table without lookup code,
        // and reordering enum members can never corrupt data.
        b.Properties<EventStatus>().HaveConversion<string>().HaveMaxLength(32);
        b.Properties<EventTrigger>().HaveConversion<string>().HaveMaxLength(32);
        // Priority is the exception: it is ORDERED (dashboard sorts by it), so it is stored as int -
        // as a string "Critical" < "High" < "Low" < "Normal" would sort alphabetically, i.e. wrongly.
        b.Properties<EventPriority>().HaveConversion<int>();
        b.Properties<UserRole>().HaveConversion<string>().HaveMaxLength(16);

        // SQLite (tests / zero-install demo) cannot ORDER BY DateTimeOffset; SQL Server uses native datetimeoffset.
        if (Database.IsSqlite())
            b.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }
}
