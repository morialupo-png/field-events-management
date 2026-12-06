using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FieldEvents.Contracts;
using FieldEvents.Infrastructure.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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
        var vapid = NewVapidKeys();                                          // temporary keys, this test only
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
        var req = Assert.Single(pushService.Requests, r => r.Url == Endpoint);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal(Endpoint, req.Url);
        Assert.True(req.Headers.ContainsKey("TTL"));

        // 2. VAPID (RFC 8292): "vapid t=<JWT>, k=<public key>", the JWT for that push service and
        //    signed with the server's VAPID key (what FCM checks).
        var authHeader = req.Headers["Authorization"];
        Assert.StartsWith("vapid ", authHeader);
        Assert.Equal(vapid.PublicKey, HeaderParam(authHeader["vapid ".Length..], "k"));
        var jwt = HeaderParam(authHeader["vapid ".Length..], "t").Split('.');
        var claims = JsonDocument.Parse(FromB64Url(jwt[1])).RootElement;
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        Assert.True(claims.GetProperty("exp").GetInt64() > DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        using (var verify = ECDsa.Create(PointToParams(FromB64Url(vapid.PublicKey))))
            Assert.True(verify.VerifyData(Encoding.ASCII.GetBytes($"{jwt[0]}.{jwt[1]}"), FromB64Url(jwt[2]), HashAlgorithmName.SHA256));

        // 3. Payload: decrypts only with the subscription's keys (what the browser does), and carries
        //    the text and the link the Service Worker shows and opens.
        Assert.Equal("aes128gcm", req.Headers["Content-Encoding"]);
        var json = DecryptAes128Gcm(req.Body, browserKey, auth);
        var payload = JsonDocument.Parse(json).RootElement;
        Assert.Equal("EventAssigned", payload.GetProperty("type").GetString());
        Assert.Contains("Transformer fire", payload.GetProperty("title").GetString());
        Assert.Equal($"/technician/events/{eventId}", payload.GetProperty("url").GetString());
    }

    [Fact]
    public async Task Offline_dispatcher_gets_a_push_for_a_new_event()
    {
        const string endpoint = "https://fcm.googleapis.com/fcm/send/ci-test-dispatcher";
        var vapid = NewVapidKeys();
        using var browserKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var auth = RandomNumberGenerator.GetBytes(16);
        var pushService = new CapturingPushService();
        await using var app = PushEnabledApp(vapid, pushService);

        var dispatcher = app.CreateClient();
        dispatcher.DefaultRequestHeaders.Authorization = new("Bearer", await app.CreateClient().LoginAsync("dispatcher"));
        await Subscribe(dispatcher, endpoint, browserKey, auth);

        // An event arrives from the Agent while no dispatcher is connected.
        var agent = app.CreateClient();
        agent.DefaultRequestHeaders.Add(AgentHeaders.AgentId, ApiFactory.AgentId);
        agent.DefaultRequestHeaders.Add(AgentHeaders.AgentKey, ApiFactory.AgentKey);
        var res = await agent.PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest("Gas leak at night"));
        var eventId = (await res.Content.ReadFromJsonAsync<IngestEventResponse>())!.EventId;

        var req = Assert.Single(pushService.Requests, r => r.Url == endpoint);
        var payload = JsonDocument.Parse(DecryptAes128Gcm(req.Body, browserKey, auth)).RootElement;
        Assert.Equal("EventCreated", payload.GetProperty("type").GetString());
        Assert.Contains("Gas leak at night", payload.GetProperty("title").GetString());
        Assert.Equal($"/dispatcher/events/{eventId}", payload.GetProperty("url").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Subscription_is_removed_when_the_push_service_says_it_no_longer_exists(HttpStatusCode status)
    {
        var endpoint = $"https://fcm.googleapis.com/fcm/send/ci-test-expired-{(int)status}";
        var vapid = NewVapidKeys();
        using var browserKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var pushService = new CapturingPushService(status);
        await using var app = PushEnabledApp(vapid, pushService);
        HttpClient Client(string token) { var c = app.CreateClient(); c.DefaultRequestHeaders.Authorization = new("Bearer", token); return c; }

        var tech = Client(await app.CreateClient().LoginAsync("tech2"));
        await Subscribe(tech, endpoint, browserKey, RandomNumberGenerator.GetBytes(16));
        var dispatcher = Client(await app.CreateClient().LoginAsync("dispatcher"));

        async Task AssignNewEvent()
        {
            var r = await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest("Broken valve"));
            var id = (await r.Content.ReadFromJsonAsync<IngestEventResponse>())!.EventId;
            Assert.Equal(HttpStatusCode.NoContent,
                (await dispatcher.PostAsJsonAsync($"/api/events/{id}/assign", new { technicianId = ApiFactory.Tech2Id })).StatusCode);
        }

        await AssignNewEvent();                                   // push service answers 410 / 404 ...
        Assert.Single(pushService.Requests, r => r.Url == endpoint);
        await AssignNewEvent();                                   // ... so the subscription was deleted: no second call
        Assert.Single(pushService.Requests, r => r.Url == endpoint);
    }

    private WebApplicationFactory<Program> PushEnabledApp((string PublicKey, string PrivateKey) vapid, CapturingPushService pushService) =>
        _f.WithWebHostBuilder(b =>
        {
            b.UseSetting("WebPush:PublicKey", vapid.PublicKey);
            b.UseSetting("WebPush:PrivateKey", vapid.PrivateKey);
            b.ConfigureTestServices(s => s.AddHttpClient(WebPushNotifier.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => pushService));
        });

    private static async Task Subscribe(HttpClient user, string endpoint, ECDiffieHellman browserKey, byte[] auth)
    {
        var res = await user.PostAsJsonAsync("/api/push/subscriptions", new
        {
            endpoint,
            keys = new { p256dh = B64Url(PublicPoint(browserKey)), auth = B64Url(auth) }
        });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
    }

    // ---- RFC 8291 + RFC 8188 ("aes128gcm"), the receiving side (what the browser does) --------------

    private static string DecryptAes128Gcm(byte[] body, ECDiffieHellman browserKey, byte[] auth)
    {
        // Header: salt(16) | record size(4) | key id length(1) | key id = server's ephemeral public key.
        var salt = body[..16];
        int idLen = body[20];
        var serverPublic = body[21..(21 + idLen)];
        var record = body[(21 + idLen)..];

        using var server = ECDiffieHellman.Create(PointToParams(serverPublic));
        var shared = browserKey.DeriveRawSecretAgreement(server.PublicKey);
        var browserPublic = PublicPoint(browserKey);

        var prkKey = Hmac(auth, shared);
        var ikm = Hmac(prkKey, [.. "WebPush: info\0"u8, .. browserPublic, .. serverPublic, 1])[..32];
        var prk = Hmac(salt, ikm);
        var cek = Hmac(prk, [.. "Content-Encoding: aes128gcm\0"u8, 1])[..16];
        var nonce = Hmac(prk, [.. "Content-Encoding: nonce\0"u8, 1])[..12];

        var plain = new byte[record.Length - 16];
        using (var aes = new AesGcm(cek, 16))
            aes.Decrypt(nonce, record[..^16], record[^16..], plain);
        var end = Array.LastIndexOf(plain, (byte)2);                    // last record: content | 0x02 | zero padding
        return Encoding.UTF8.GetString(plain, 0, end);
    }

    private static (string PublicKey, string PrivateKey) NewVapidKeys()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = k.ExportParameters(true);
        return (B64Url([4, .. p.Q.X!, .. p.Q.Y!]), B64Url(p.D!));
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
    private sealed class CapturingPushService(HttpStatusCode answer = HttpStatusCode.Created) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var headers = r.Headers.Concat(r.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            var body = r.Content is null ? [] : await r.Content.ReadAsByteArrayAsync(ct);
            lock (Requests) Requests.Add(new(r.Method, r.RequestUri!.ToString(), headers, body));
            return new HttpResponseMessage(answer);
        }
    }
}
