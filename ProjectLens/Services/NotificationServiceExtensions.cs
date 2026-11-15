using Radzen;

namespace ProjectLens.Services;

public static class NotificationServiceExtensions
{
    public static void NotifyFrosted(this NotificationService notifications, NotificationSeverity severity,
        string summary, string detail, double duration = 3000)
    {
        notifications.Notify(new NotificationMessage
        {
            Severity = severity,
            Summary = summary,
            Detail = detail,
            Duration = duration,
            Style = "--pl-smoky-message: 1"
        });
    }
}
