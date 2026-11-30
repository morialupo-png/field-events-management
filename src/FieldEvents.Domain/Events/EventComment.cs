namespace FieldEvents.Domain.Events;

public class EventComment
{
    private EventComment() { } // EF

    internal EventComment(Guid eventId, Guid authorUserId, string text, DateTimeOffset createdAt)
    {
        Id = Guid.NewGuid();
        EventId = eventId;
        AuthorUserId = authorUserId;
        Text = text;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public Guid AuthorUserId { get; private set; }
    public string Text { get; private set; } = default!;
    public DateTimeOffset CreatedAt { get; private set; }
}
