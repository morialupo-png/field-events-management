namespace FieldEvents.Domain.Users;

/// <summary>
/// A Web Push subscription of one browser/device of a user (a user may have several devices).
/// Used to reach the user when the browser is closed.
/// </summary>
public class PushSubscription
{
    private PushSubscription() { } // EF

    public PushSubscription(Guid userId, string endpoint, string p256dh, string auth, DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        UserId = userId;
        Endpoint = endpoint;
        P256dh = p256dh;
        Auth = auth;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Endpoint { get; private set; } = default!;
    public string P256dh { get; private set; } = default!;
    public string Auth { get; private set; } = default!;
    public DateTimeOffset CreatedAt { get; private set; }

    public void Refresh(Guid userId, string p256dh, string auth)
    {
        UserId = userId;
        P256dh = p256dh;
        Auth = auth;
    }
}
