using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public static class WBSProgressCalculator
{
    public static WBSProgressSummaryDTO Calculate(WBSGridDataDTO data, DateTime today)
    {
        var phases = data.Phases.Where(phase => phase.ProjectPhaseId.HasValue).Select(phase => new WBSPhaseProgressDTO
        {
            ProjectPhaseId = phase.ProjectPhaseId!.Value, Name = phase.Name
        }).ToList();
        var byPhaseId = phases.ToDictionary(phase => phase.ProjectPhaseId);
        var overall = new WBSProgressCountsDTO();
        foreach (var row in data.Rows)
        {
            var assigned = row.Phases.Where(phase => phase.HasTaskDetail &&
                phase.ProjectPhaseId.HasValue && byPhaseId.ContainsKey(phase.ProjectPhaseId.Value)).ToArray();
            // A task belongs to this project through its saved phase details.
            if (assigned.Length == 0) continue;
            var taskOverdue = false;
            foreach (var phase in assigned)
            {
                var overdue = IsOverdue(phase, today);
                Add(byPhaseId[phase.ProjectPhaseId!.Value].Counts, phase.TaskStatus, overdue);
                taskOverdue |= overdue;
            }
            Add(overall, OverallStatus(assigned), taskOverdue);
        }
        foreach (var phase in phases) phase.Unassigned = overall.Total - phase.Counts.Total;
        return new() { AsOfDate = today.Date, Overall = overall, Phases = phases };
    }

    public static int CountWorkingDays(DateTime start, DateTime end)
    {
        if (end.Date < start.Date) return 0;
        var days = (end.Date - start.Date).Days + 1;
        var workingDays = days / 7 * 5;
        for (var offset = 0; offset < days % 7; offset++)
        {
            var weekday = ((int)start.DayOfWeek + offset) % 7;
            if (weekday is not (0 or 6)) workingDays++;
        }
        return workingDays;
    }

    public static bool IsOverdue(WBSTaskDetailDTO phase, DateTime today)
    {
        if (!phase.HasTaskDetail || phase.PlanStartDate is not DateTime planStart ||
            phase.PlanEndDate is not DateTime planEnd || phase.ActualStartDate is not DateTime actualStart)
            return false;
        var actualEnd = phase.ActualEndDate ?? today;
        // Invalid or future intervals cannot establish a duration overrun.
        if (planEnd.Date < planStart.Date || actualEnd.Date < actualStart.Date) return false;
        return CountWorkingDays(actualStart, actualEnd) > CountWorkingDays(planStart, planEnd);
    }

    private static byte? OverallStatus(WBSTaskDetailDTO[] phases)
    {
        if (phases.Any(phase => phase.TaskStatus is null or > WBSDefaults.TASK_STATUS_CANCELLED)) return null;
        if (phases.All(phase => phase.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED)) return WBSDefaults.TASK_STATUS_COMPLETED;
        if (phases.All(phase => phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED)) return WBSDefaults.TASK_STATUS_CANCELLED;
        if (phases.Any(phase => phase.TaskStatus == WBSDefaults.TASK_STATUS_IN_PROGRESS)) return WBSDefaults.TASK_STATUS_IN_PROGRESS;
        if (phases.Any(phase => phase.TaskStatus == WBSDefaults.TASK_STATUS_ON_HOLD)) return WBSDefaults.TASK_STATUS_ON_HOLD;
        if (phases.Any(phase => phase.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED)) return WBSDefaults.TASK_STATUS_IN_PROGRESS;
        return WBSDefaults.TASK_STATUS_NOT_STARTED;
    }

    private static void Add(WBSProgressCountsDTO counts, byte? status, bool overdue)
    {
        counts.Total++;
        switch (status)
        {
            case WBSDefaults.TASK_STATUS_NOT_STARTED: counts.NotStarted++; break;
            case WBSDefaults.TASK_STATUS_IN_PROGRESS: counts.InProgress++; break;
            case WBSDefaults.TASK_STATUS_COMPLETED: counts.Completed++; break;
            case WBSDefaults.TASK_STATUS_ON_HOLD: counts.OnHold++; break;
            case WBSDefaults.TASK_STATUS_CANCELLED: counts.Cancelled++; break;
            default: counts.Unknown++; break;
        }
        if (overdue) counts.Overdue++;
    }
}
