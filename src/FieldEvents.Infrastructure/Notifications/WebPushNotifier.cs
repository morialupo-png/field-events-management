using System.Net;
using System.Text.Json;
using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;

namespace FieldEvents.Infrastructure.Notifications;

public sealed class VapidOptions
{
    public const string Section = "WebPush";
    /// <summary>mailto: or https: contact required by the push services.</summary>
    public string Subject { get; set; } = "mailto:admin@example.org";
    public string PublicKey { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(PrivateKey);

    /// <summary>
    /// Push services the server may call (host or parent domain). The endpoint URL comes from the
    /// client, so without this list the server could be pointed at an arbitrary host (SSRF).
    /// Defaults: Chrome/Edge (FCM), Firefox, Windows (WNS), Safari. Override in configuration.
    /// </summary>
    public string[] AllowedEndpointHosts { get; set; } =
        ["fcm.googleapis.com", "push.services.mozilla.com", "notify.windows.com", "push.apple.com"];

    /// <summary>https, default port, a DNS name (no IP literal) under an allowed push-service domain.</summary>
    public bool IsAllowedEndpoint(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && uri.HostNameType == UriHostNameType.Dns
        && AllowedEndpointHosts.Any(h =>
            uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Web Push (RFC 8030 + VAPID RFC 8292). The browser vendor's push service (FCM / Mozilla / Apple)
/// keeps the message and wakes the Service Worker even when no tab is open. Payload is encrypted
/// end-to-end with the subscription keys (p256dh/auth) using the "aes128gcm" encoding of RFC 8291,
/// so the push service cannot read it.
/// </summary>
public sealed class WebPushNotifier(
    IPushSubscriptionRepository subscriptions,
    IUnitOfWork uow,
    IOptions<VapidOptions> options,
    IHttpClientFactory httpClients,
    ILogger<WebPushNotifier> logger) : IPushNotifier
{
    /// <summary>Named HttpClient for calls to the push services (pooled handlers; replaceable in tests).</summary>
    public const string HttpClientName = "webpush";

    public async Task SendToUsersAsync(IReadOnlyCollection<Guid> userIds, UserNotification n, CancellationToken ct)
    {
        if (userIds.Count == 0) return;
        var vapid = options.Value;
        if (!vapid.IsConfigured)
        {
            logger.LogWarning("Web Push is not configured (missing VAPID keys) - {Count} offline user(s) not notified of {Type}", userIds.Count, n.Type);
            return;
        }

        var subs = await subscriptions.ListForUsersAsync(userIds, ct);
        var payload = JsonSerializer.Serialize(new { type = n.Type, title = n.Title, body = n.Body, url = n.Url },
            JsonSerializerOptions.Web);
        using var auth = new VapidAuthentication(vapid.PublicKey, vapid.PrivateKey) { Subject = vapid.Subject };
        var client = new PushServiceClient(httpClients.CreateClient(HttpClientName))
        {
            DefaultAuthentication = auth,
            DefaultAuthenticationScheme = VapidAuthenticationScheme.Vapid   // "vapid t=..., k=..." (RFC 8292)
        };
        var removed = false;

        foreach (var s in subs)
        {
            // Defence in depth: never call a host outside the allow-list, even if one was stored earlier.
            if (!vapid.IsAllowedEndpoint(s.Endpoint))
            {
                logger.LogWarning("Skipping push subscription {SubscriptionId}: endpoint host is not an allowed push service", s.Id);
                continue;
            }
            try
            {
                var subscription = new Lib.Net.Http.WebPush.PushSubscription { Endpoint = s.Endpoint };
                subscription.SetKey(PushEncryptionKeyName.P256DH, s.P256dh);
                subscription.SetKey(PushEncryptionKeyName.Auth, s.Auth);
                await client.RequestPushMessageDeliveryAsync(subscription, new PushMessage(payload) { Urgency = PushMessageUrgency.High }, ct);
            }
            catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                // Browser unsubscribed / subscription expired - clean up.
                subscriptions.Remove(s);
                removed = true;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Web Push to subscription {SubscriptionId} failed", s.Id);
            }
        }

        if (removed) await uow.SaveChangesAsync(ct);
    }
}
