using FieldEvents.Domain.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FieldEvents.Infrastructure.Persistence;

/// <summary>Demo users for local runs (dispatcher + technicians). Not used in production.</summary>
public static class DbSeeder
{
    public const string DemoPassword = "Demo123!";

    public static readonly (Guid Id, string UserName, string Name, UserRole Role)[] DemoUsers =
    [
        (Guid.Parse("11111111-1111-1111-1111-111111111111"), "dispatcher", "דנה (סדרנית)", UserRole.Dispatcher),
        (Guid.Parse("22222222-2222-2222-2222-222222222221"), "tech1", "יוסי (טכנאי)", UserRole.Technician),
        (Guid.Parse("22222222-2222-2222-2222-222222222222"), "tech2", "רונית (טכנאית)", UserRole.Technician),
        (Guid.Parse("22222222-2222-2222-2222-222222222223"), "tech3", "אבי (טכנאי)", UserRole.Technician),
    ];

    public static async Task SeedAsync(FieldEventsDbContext db, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(ct)) return;
        var hasher = new PasswordHasher<AppUser>();
        foreach (var (id, userName, name, role) in DemoUsers)
        {
            var u = new AppUser(id, userName, name, role);
            u.SetPasswordHash(hasher.HashPassword(u, DemoPassword));
            db.Users.Add(u);
        }
        await db.SaveChangesAsync(ct);
    }
}
