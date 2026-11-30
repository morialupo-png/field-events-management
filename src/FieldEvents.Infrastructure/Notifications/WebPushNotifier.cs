using System.Net;
using System.Text.Json;
using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebPush;

namespace FieldEvents.Infrastructure.Notifications;

public sealed class VapidOptions
{
    public const string Section = "WebPush";
    /// <summary>mailto: or https: contact required by the push services.</summary>
    public string Subject { get; set; } = "mailto:admin@example.org";
    public string PublicKey { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(PrivateKey);
}

/// <summary>
/// Web Push (RFC 8030 + VAPID RFC 8292). The browser vendor's push service (FCM / Mozilla / Apple)
/// keeps the message and wakes the Service Worker even when no tab is open. Payload is encrypted
/// end-to-end with the subscription keys (p256dh/auth), so the push service cannot read it.
/// </summary>
public sealed class WebPushNotifier(
    IPushSubscriptionRepository subscriptions,
    IUnitOfWork uow,
    IOptions<VapidOptions> options,
    ILogger<WebPushNotifier> logger) : IPushNotifier
{
    private static readonly WebPushClient Client = new();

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
        var details = new VapidDetails(vapid.Subject, vapid.PublicKey, vapid.PrivateKey);
        var removed = false;

        foreach (var s in subs)
        {
            try
            {
                await Client.SendNotificationAsync(new WebPush.PushSubscription(s.Endpoint, s.P256dh, s.Auth), payload, details, ct);
            }
            catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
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
