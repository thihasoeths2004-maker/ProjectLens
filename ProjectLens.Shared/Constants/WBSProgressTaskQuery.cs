using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public static class WBSProgressTaskQuery
{
    public static IEnumerable<WBSProgressTaskDTO> Select(WBSProgressSummaryDTO summary, WBSProgressTaskSelection selection)
    {
        foreach (var task in summary.Tasks)
        {
            if (selection.ProjectPhaseId is int phaseId)
            {
                var phase = task.Phases.FirstOrDefault(p => p.ProjectPhaseId == phaseId);
                if (phase != null && Matches(selection.Category, phase.Status, phase.HasManHourOverrun, phase.IsDeadlineOverdue))
                    yield return task;
            }
            else if (Matches(selection.Category, task.Status, task.HasManHourOverrun, task.IsDeadlineOverdue))
                yield return task;
        }
    }

    private static bool Matches(WBSProgressCategory category, byte? status, bool hours, bool? deadline) => category switch
    {
        WBSProgressCategory.ManHourOverrun => hours,
        WBSProgressCategory.DeadlineOverdue => deadline == true,
        _ => category == StatusCategory(status)
    };

    public static WBSProgressCategory StatusCategory(byte? status) => status switch
    {
        WBSDefaults.TASK_STATUS_COMPLETED => WBSProgressCategory.Completed,
        WBSDefaults.TASK_STATUS_IN_PROGRESS => WBSProgressCategory.InProgress,
        WBSDefaults.TASK_STATUS_NOT_STARTED => WBSProgressCategory.NotStarted,
        WBSDefaults.TASK_STATUS_ON_HOLD => WBSProgressCategory.OnHold,
        WBSDefaults.TASK_STATUS_CANCELLED => WBSProgressCategory.Cancelled,
        _ => WBSProgressCategory.Unknown
    };

    public static string Label(WBSProgressCategory category) => category switch
    {
        WBSProgressCategory.Completed => "Completed",
        WBSProgressCategory.InProgress => "In progress",
        WBSProgressCategory.NotStarted => "Not started",
        WBSProgressCategory.OnHold => "On hold",
        WBSProgressCategory.Cancelled => "Cancelled",
        WBSProgressCategory.ManHourOverrun => "Man-hour overrun",
        WBSProgressCategory.DeadlineOverdue => "Deadline overdue",
        _ => "Unknown status"
    };
}
