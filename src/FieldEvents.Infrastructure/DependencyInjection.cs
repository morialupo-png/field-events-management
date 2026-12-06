using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Notifications;
using FieldEvents.Infrastructure.Notifications;
using FieldEvents.Infrastructure.Persistence;
using FieldEvents.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FieldEvents.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Database:Provider = SqlServer (default, production) | Sqlite (zero-install demo / tests).
    /// The domain and application layers are unaware of the provider.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var provider = config["Database:Provider"] ?? "SqlServer";
        var cs = config.GetConnectionString("FieldEvents")
                 ?? throw new InvalidOperationException("ConnectionStrings:FieldEvents is missing.");

        services.AddDbContext<FieldEventsDbContext>(o =>
        {
            if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
                o.UseSqlite(cs);
            else
                o.UseSqlServer(cs, sql => sql.EnableRetryOnFailure(maxRetryCount: 5));
        });

        services.AddScoped<IFieldEventRepository, FieldEventRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IPushSubscriptionRepository, PushSubscriptionRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        services.AddSingleton<IPresenceTracker, InMemoryPresenceTracker>();
        services.Configure<VapidOptions>(config.GetSection(VapidOptions.Section));
        services.AddHttpClient(WebPushNotifier.HttpClientName);
        services.AddScoped<IPushNotifier, WebPushNotifier>();
        return services;
    }

    /// <param name="seedDemoUsers">
    /// Creates the demo users (known password). Pass true only in Development / Testing:
    /// a Production database must never get accounts with a published password.
    /// </param>
    public static async Task InitializeDatabaseAsync(this IServiceProvider sp, bool seedDemoUsers, CancellationToken ct = default)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FieldEventsDbContext>();
        if (db.Database.IsSqlServer())
            await db.Database.MigrateAsync(ct);    // versioned schema changes (migrations folder)
        else
            await db.Database.EnsureCreatedAsync(ct);
        if (seedDemoUsers)
            await DbSeeder.SeedAsync(db, ct);
    }
}
