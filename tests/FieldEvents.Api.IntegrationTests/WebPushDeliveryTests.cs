using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FieldEvents.Contracts;
using FieldEvents.Infrastructure.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>
/// Web Push from the server side, end to end except for the real push service: temporary VAPID keys,
/// a technician's subscription with browser-style keys, an assignment while the technician is offline.
/// The HTTP call to the push service is captured instead of sent, then checked the way the push
/// service and the browser would: VAPID signature, and the payload decrypted with the subscription keys.
/// Not covered here: the push service delivering it and the OS showing it with the browser closed.
/// </summary>
public sealed class WebPushDeliveryTests : IClassFixture<ApiFactory>
{
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/ci-test-subscription";
    private readonly ApiFactory _f;
    public WebPushDeliveryTests(ApiFactory f) => _f = f;

    [Fact]
    public async Task Offline_technician_gets_an_encrypted_signed_push_with_a_link_to_the_event()
    {
        var vapid = WebPush.VapidHelper.GenerateVapidKeys();               // temporary keys, this test only
        using var browserKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var auth = RandomNumberGenerator.GetBytes(16);
        var pushService = new CapturingPushService();

        await using var app = _f.WithWebHostBuilder(b =>
        {
            b.UseSetting("WebPush:PublicKey", vapid.PublicKey);
            b.UseSetting("WebPush:PrivateKey", vapid.PrivateKey);
            b.ConfigureTestServices(s => s.AddHttpClient(WebPushNotifier.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => pushService));
        });
        HttpClient Client(string token) { var c = app.CreateClient(); c.DefaultRequestHeaders.Authorization = new("Bearer", token); return c; }

        // Technician subscribes (as the browser does), then is offline: no SignalR connection.
        var tech = Client(await app.CreateClient().LoginAsync("tech1"));
        var sub = await tech.PostAsJsonAsync("/api/push/subscriptions", new
        {
            endpoint = Endpoint,
            keys = new { p256dh = B64Url(PublicPoint(browserKey)), auth = B64Url(auth) }
        });
        Assert.Equal(HttpStatusCode.NoContent, sub.StatusCode);

        var ingest = await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest("Transformer fire"));
        var eventId = (await ingest.Content.ReadFromJsonAsync<IngestEventResponse>())!.EventId;

        var dispatcher = Client(await app.CreateClient().LoginAsync("dispatcher"));
        var assign = await dispatcher.PostAsJsonAsync($"/api/events/{eventId}/assign", new { technicianId = ApiFactory.Tech1Id });
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);

        // 1. Sent to the subscription's push service endpoint.
        var req = Assert.Single(pushService.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal(Endpoint, req.Url);
        Assert.True(req.Headers.ContainsKey("TTL"));

        // 2. VAPID: a JWT for that push service, signed with the server's VAPID key (what FCM checks).
        var authHeader = req.Headers["Authorization"];
        Assert.StartsWith("WebPush ", authHeader);
        var jwt = authHeader["WebPush ".Length..].Split('.');
        var claims = JsonDocument.Parse(FromB64Url(jwt[1])).RootElement;
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        Assert.True(claims.GetProperty("exp").GetInt64() > DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        using (var verify = ECDsa.Create(PointToParams(FromB64Url(vapid.PublicKey))))
            Assert.True(verify.VerifyData(Encoding.ASCII.GetBytes($"{jwt[0]}.{jwt[1]}"), FromB64Url(jwt[2]), HashAlgorithmName.SHA256));
        Assert.Contains($"p256ecdsa={vapid.PublicKey}", req.Headers["Crypto-Key"]);

        // 3. Payload: decrypts only with the subscription's keys (what the browser does), and carries
        //    the text and the link the Service Worker shows and opens.
        Assert.Equal("aesgcm", req.Headers["Content-Encoding"]);
        var json = DecryptAesGcm(req, browserKey, auth);
        var payload = JsonDocument.Parse(json).RootElement;
        Assert.Equal("EventAssigned", payload.GetProperty("type").GetString());
        Assert.Contains("Transformer fire", payload.GetProperty("title").GetString());
        Assert.Equal($"/technician/events/{eventId}", payload.GetProperty("url").GetString());
    }

    // ---- RFC 8291 (draft "aesgcm" encoding used by the WebPush library), receiving side ----------

    private static string DecryptAesGcm(CapturedRequest req, ECDiffieHellman browserKey, byte[] auth)
    {
        var salt = FromB64Url(HeaderParam(req.Headers["Encryption"], "salt"));
        var serverPublic = FromB64Url(HeaderParam(req.Headers["Crypto-Key"], "dh"));
        using var server = ECDiffieHellman.Create(PointToParams(serverPublic));
        var shared = browserKey.DeriveRawSecretAgreement(server.PublicKey);
        var browserPublic = PublicPoint(browserKey);

        var ikm = Hmac(Hmac(auth, shared), [.. "Content-Encoding: auth\0"u8, 1])[..32];
        byte[] context = [.. "P-256\0"u8, 0, 65, .. browserPublic, 0, 65, .. serverPublic];
        var prk = Hmac(salt, ikm);
        var cek = Hmac(prk, [.. "Content-Encoding: aesgcm\0"u8, .. context, 1])[..16];
        var nonce = Hmac(prk, [.. "Content-Encoding: nonce\0"u8, .. context, 1])[..12];

        var body = req.Body;
        var plain = new byte[body.Length - 16];
        using (var aes = new AesGcm(cek, 16))
            aes.Decrypt(nonce, body[..^16], body[^16..], plain);
        var padding = (plain[0] << 8) | plain[1];
        return Encoding.UTF8.GetString(plain, 2 + padding, plain.Length - 2 - padding);
    }

    private static byte[] Hmac(byte[] key, byte[] data) => HMACSHA256.HashData(key, data);
    private static string HeaderParam(string header, string name) =>
        header.Split(';', ',').Select(p => p.Trim()).First(p => p.StartsWith(name + "="))[(name.Length + 1)..];
    private static byte[] PublicPoint(ECDiffieHellman k)
    {
        var q = k.ExportParameters(false).Q;
        return [4, .. q.X!, .. q.Y!];
    }
    private static ECParameters PointToParams(byte[] p) => new()
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = p[1..33], Y = p[33..65] }
    };
    private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] FromB64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    private sealed record CapturedRequest(HttpMethod Method, string Url, Dictionary<string, string> Headers, byte[] Body);

    /// <summary>Stands in for FCM: records the request and answers 201 Created like a push service.</summary>
    private sealed class CapturingPushService : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var headers = r.Headers.Concat(r.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            var body = r.Content is null ? [] : await r.Content.ReadAsByteArrayAsync(ct);
            lock (Requests) Requests.Add(new(r.Method, r.RequestUri!.ToString(), headers, body));
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }
}
