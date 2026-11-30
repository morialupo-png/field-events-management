using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using FieldEvents.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace FieldEvents.Api.Auth;

public sealed class AgentClientOptions
{
    public const string Section = "Agents";
    /// <summary>Registered agents: id -> SHA-256 (hex) of the agent key. Raw keys are never stored on the server.</summary>
    public Dictionary<string, string> KeyHashes { get; set; } = new();
}

/// <summary>
/// Machine-to-machine authentication for Agents (separate scheme from user JWTs, so an agent key
/// can never call user endpoints and a user token can never ingest events).
/// <para>Production hardening: mutual TLS (client certificate per agent) or OAuth2 client-credentials
/// from the IdP; the scheme name/policy stay the same so endpoints are unaffected.</para>
/// </summary>
public sealed class AgentApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptionsMonitor<AgentClientOptions> agents)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AgentApiKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(AgentHeaders.AgentId, out var id) ||
            !Request.Headers.TryGetValue(AgentHeaders.AgentKey, out var key))
            return Task.FromResult(AuthenticateResult.NoResult());

        if (!agents.CurrentValue.KeyHashes.TryGetValue(id.ToString(), out var expectedHex))
            return Task.FromResult(AuthenticateResult.Fail("Unknown agent."));

        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString()));
        byte[] expected;
        try { expected = Convert.FromHexString(expectedHex); }
        catch (FormatException) { return Task.FromResult(AuthenticateResult.Fail("Bad agent configuration.")); }

        // Constant-time comparison - prevents timing attacks on the key.
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            return Task.FromResult(AuthenticateResult.Fail("Invalid agent key."));

        var identity = new ClaimsIdentity([new Claim("sub", id.ToString()), new Claim("role", "Agent")], SchemeName, "sub", "role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
