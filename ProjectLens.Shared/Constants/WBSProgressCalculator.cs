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
                Add(byPhaseId[phase.ProjectPhaseId!.Value].Counts, phase.TaskStatus, overdue,
                    PhaseDeadlineResult(phase), phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED);
                taskOverdue |= overdue;
            }
            var deliveryPhases = assigned.Where(phase => phase.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED).ToArray();
            Add(overall, OverallStatus(assigned), taskOverdue, TaskDeadlineResult(deliveryPhases), deliveryPhases.Length == 0);
        }
        foreach (var phase in phases) phase.Unassigned = overall.Total - phase.Counts.Total;
        return new() { AsOfDate = today.Date, Overall = overall, Phases = phases };
    }

    public static int CountWorkingDays(DateTime start, DateTime end,
        IEnumerable<WorkingCalendarDto>? calendar = null) =>
        WorkingDayCalculator.CountWorkingDays(start, end, calendar);

    public static bool IsOverdue(WBSTaskDetailDTO phase, DateTime today)
    {
        // The hours-only rule also covers the previous combined day-and-hours rule.
        // Dates and status do not gate an hour overrun.
        return phase.HasTaskDetail && phase.PlanManHour is decimal planHours &&
            phase.ActualManHour is decimal actualHours && planHours >= 0 && actualHours >= 0 &&
            actualHours > planHours;
    }

    // Null means delivery cannot be assessed yet, rather than implying it was on time.
    private static bool? PhaseDeadlineResult(WBSTaskDetailDTO phase)
    {
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED || !HasDeadlineDates(phase)) return null;
        return phase.ActualEndDate!.Value.Date > phase.PlanEndDate!.Value.Date;
    }

    private static bool? TaskDeadlineResult(WBSTaskDetailDTO[] deliveryPhases)
    {
        if (deliveryPhases.Length == 0 || deliveryPhases.Any(phase =>
            phase.TaskStatus != WBSDefaults.TASK_STATUS_COMPLETED || !HasDeadlineDates(phase))) return null;
        // There is no separate task deadline: infer final delivery from all applicable phases,
        // independently of display order. An earlier milestone delay may be recovered.
        var target = deliveryPhases.Max(phase => phase.PlanEndDate!.Value.Date);
        var delivered = deliveryPhases.Max(phase => phase.ActualEndDate!.Value.Date);
        return delivered > target;
    }

    private static bool HasDeadlineDates(WBSTaskDetailDTO phase) =>
        phase.PlanEndDate is DateTime plan && plan.Date != DateTime.MinValue.Date &&
        phase.ActualEndDate is DateTime actual && actual.Date != DateTime.MinValue.Date;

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

    private static void Add(WBSProgressCountsDTO counts, byte? status, bool overdue, bool? deadlineResult, bool deadlineCancelled)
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
        if (deadlineCancelled) counts.DeadlineCancelled++;
        if (deadlineResult.HasValue) counts.DeadlineAssessed++;
        if (deadlineResult == true) counts.DeadlineOverdue++;
    }
}
