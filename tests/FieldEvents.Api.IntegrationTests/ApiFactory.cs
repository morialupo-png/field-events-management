using FieldEvents.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>
/// Hosts the real API in-memory (same Program.cs, same DI, same auth).
/// Default: a throw-away SQLite database, so the tests run without installing anything.
/// When the FE_TEST_SQLSERVER environment variable holds a SQL Server connection string
/// (without a database name), each factory creates its own database on that server through
/// the real EF Core migrations, and drops it when disposed.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string AgentId = "agent-test";
    public const string AgentKey = "test-agent-key";
    public const string JwtSigningKey = "integration-tests-signing-key-0123456789abcdef";

    private static readonly string? SqlServerBase = Environment.GetEnvironmentVariable("FE_TEST_SQLSERVER");
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"fe-tests-{Guid.NewGuid():N}.db");
    private readonly string _sqlDbName = $"fe_tests_{Guid.NewGuid():N}";

    public static readonly Guid DispatcherId = DbSeeder.DemoUsers[0].Id;
    public static readonly Guid Tech1Id = DbSeeder.DemoUsers[1].Id;
    public static readonly Guid Tech2Id = DbSeeder.DemoUsers[2].Id;
    public static readonly Guid Tech3Id = DbSeeder.DemoUsers[3].Id;

    public static bool UsesSqlServer => !string.IsNullOrWhiteSpace(SqlServerBase);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        if (SqlServerBase is { } sqlServerBase && !string.IsNullOrWhiteSpace(sqlServerBase))
        {
            builder.UseSetting("Database:Provider", "SqlServer");
            builder.UseSetting("ConnectionStrings:FieldEvents", $"{sqlServerBase.TrimEnd(';')};Database={_sqlDbName}");
        }
        else
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("ConnectionStrings:FieldEvents", $"Data Source={_dbPath}");
        }
        builder.UseSetting("Jwt:SigningKey", JwtSigningKey);
        builder.UseSetting($"Agents:KeyHashes:{AgentId}",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AgentKey))));
    }

    protected override void Dispose(bool disposing)
    {
        if (UsesSqlServer)
        {
            try
            {
                using var scope = Services.CreateScope();
                scope.ServiceProvider.GetRequiredService<FieldEventsDbContext>().Database.EnsureDeleted();
            }
            catch (Exception) { /* best effort cleanup of the throw-away database */ }
        }
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}
