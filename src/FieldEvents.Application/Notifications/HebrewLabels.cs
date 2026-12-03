using FieldEvents.Domain.Events;

namespace FieldEvents.Application.Notifications;

/// <summary>Hebrew labels for notification text (toasts / Web Push), same wording as the UI.</summary>
internal static class HebrewLabels
{
    public static string Of(EventStatus s) => s switch
    {
        EventStatus.New => "חדש",
        EventStatus.Assigned => "הוקצה",
        EventStatus.InProgress => "בטיפול",
        EventStatus.WaitingForInfo => "ממתין למידע",
        EventStatus.Completed => "הושלם",
        EventStatus.Cancelled => "בוטל",
        _ => s.ToString()
    };

    public static string Of(EventPriority p) => p switch
    {
        EventPriority.Low => "נמוכה",
        EventPriority.Normal => "רגילה",
        EventPriority.High => "גבוהה",
        EventPriority.Critical => "קריטית",
        _ => p.ToString()
    };
}
