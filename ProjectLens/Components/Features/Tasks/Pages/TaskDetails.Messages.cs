using Radzen;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private void NotifyTaskMessage(NotificationSeverity severity, string summary, string? detail, double duration)
        => NotificationService?.Notify(new NotificationMessage
        {
            Severity = severity,
            Summary = summary,
            Detail = detail ?? string.Empty,
            Duration = duration,
            // Radzen portals notifications outside the page. Tag this message only.
            Style = "--pl-smoky-message: 1"
        });
}
