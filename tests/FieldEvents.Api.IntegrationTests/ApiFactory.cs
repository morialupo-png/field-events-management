using FieldEvents.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>
/// Hosts the real API in-memory (same Program.cs, same DI, same auth) against a throw-away SQLite
/// database, so the tests exercise the full pipeline without requiring SQL Server.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string AgentId = "agent-test";
    public const string AgentKey = "test-agent-key";
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"fe-tests-{Guid.NewGuid():N}.db");

    public static readonly Guid DispatcherId = DbSeeder.DemoUsers[0].Id;
    public static readonly Guid Tech1Id = DbSeeder.DemoUsers[1].Id;
    public static readonly Guid Tech2Id = DbSeeder.DemoUsers[2].Id;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:FieldEvents", $"Data Source={_dbPath}");
        builder.UseSetting("Jwt:SigningKey", "integration-tests-signing-key-0123456789abcdef");
        builder.UseSetting($"Agents:KeyHashes:{AgentId}",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AgentKey))));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}
