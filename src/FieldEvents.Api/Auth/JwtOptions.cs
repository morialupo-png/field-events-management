namespace FieldEvents.Api.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "field-events";
    public string Audience { get; set; } = "field-events-clients";
    /// <summary>Symmetric key for the DEMO token issuer. In production: Entra ID / ADFS (asymmetric, JWKS).</summary>
    public string SigningKey { get; set; } = "";
    public int LifetimeMinutes { get; set; } = 60;
}

public static class Roles
{
    public const string Dispatcher = nameof(Domain.Users.UserRole.Dispatcher);
    public const string Technician = nameof(Domain.Users.UserRole.Technician);
}

public static class Policies
{
    public const string Dispatcher = "Dispatcher";
    public const string Technician = "Technician";
    public const string AnyUser = "AnyUser";
    public const string Agent = "Agent";
}
