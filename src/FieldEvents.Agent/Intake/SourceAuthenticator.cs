using System.Security.Cryptography;
using System.Text;
using FieldEvents.Agent.Configuration;
using Microsoft.Extensions.Options;

namespace FieldEvents.Agent.Intake;

/// <summary>
/// Authenticates external sources that push to the Agent. Each source has its own key, so a
/// compromised key can be revoked for one source without touching the others.
/// Only a SHA-256 hash of the key is kept in configuration.
/// <para>Stronger alternatives per source type: HMAC signature of the body + timestamp (replay
/// protection) for webhooks, or mutual TLS for devices/gateways - same interface.</para>
/// </summary>
public interface ISourceAuthenticator
{
    SourceOptions? Authenticate(string sourceId, string? presentedKey);
}

public sealed class ApiKeySourceAuthenticator(IOptionsMonitor<AgentOptions> options) : ISourceAuthenticator
{
    public const string HeaderName = "X-Source-Key";

    public SourceOptions? Authenticate(string sourceId, string? presentedKey)
    {
        var source = options.CurrentValue.Sources.FirstOrDefault(s =>
            s.Enabled && s.Type.Equals("Webhook", StringComparison.OrdinalIgnoreCase) && s.Id == sourceId);
        if (source?.ApiKeyHash is null || string.IsNullOrEmpty(presentedKey)) return null;

        byte[] expected;
        try { expected = Convert.FromHexString(source.ApiKeyHash); } catch (FormatException) { return null; }
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(presentedKey));
        return CryptographicOperations.FixedTimeEquals(actual, expected) ? source : null;
    }
}
