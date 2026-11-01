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
        var tasks = new List<WBSProgressTaskDTO>();
        foreach (var row in data.Rows)
        {
            var assigned = row.Phases.Where(phase => phase.HasTaskDetail &&
                phase.ProjectPhaseId.HasValue && byPhaseId.ContainsKey(phase.ProjectPhaseId.Value)).ToArray();
            // A task belongs to this project through its saved phase details.
            if (assigned.Length == 0) continue;
            var taskOverdue = false;
            var taskPhases = new List<WBSProgressTaskPhaseDTO>();
            foreach (var phase in assigned)
            {
                var overdue = IsOverdue(phase, today);
                var deadline = PhaseDeadlineResult(phase, today);
                Add(byPhaseId[phase.ProjectPhaseId!.Value].Counts, phase.TaskStatus, overdue,
                    deadline.IsOverdue, phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED);
                taskPhases.Add(new()
                {
                    ProjectPhaseId = phase.ProjectPhaseId.Value, Name = byPhaseId[phase.ProjectPhaseId.Value].Name,
                    AssigneeName = phase.AssigneeName, Status = phase.TaskStatus,
                    HasManHourOverrun = overdue, IsDeadlineOverdue = deadline.IsOverdue,
                    DeadlineComparisonDate = deadline.ComparisonDate, UsesTodayForDeadline = deadline.UsesToday,
                    PlanManHour = phase.PlanManHour, ActualManHour = phase.ActualManHour,
                    PlanEndDate = phase.PlanEndDate, ActualEndDate = phase.ActualEndDate
                });
                taskOverdue |= overdue;
            }
            var deliveryPhases = assigned.Where(phase => phase.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED).ToArray();
            var assessment = WBSProgressTaskRules.Assess(WBSProgressTaskFacts.FromPhases(assigned), today);
            var status = assessment.Status;
            var taskDeadline = new DeadlineAssessment(assessment.IsDeadlineOverdue, assessment.ComparisonDate, assessment.UsesToday);
            Add(overall, status, taskOverdue, taskDeadline.IsOverdue, deliveryPhases.Length == 0);
            tasks.Add(new()
            {
                TaskId = row.TaskId,
                TaskName = assigned.Select(p => p.TaskName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "Unnamed task",
                Status = status, HasManHourOverrun = taskOverdue, IsDeadlineOverdue = taskDeadline.IsOverdue,
                PlannedDeliveryDate = taskDeadline.IsOverdue.HasValue ? deliveryPhases.Max(p => p.PlanEndDate!.Value.Date) : null,
                ActualDeliveryDate = taskDeadline.UsesToday ? null : taskDeadline.ComparisonDate,
                DeadlineComparisonDate = taskDeadline.ComparisonDate, UsesTodayForDeadline = taskDeadline.UsesToday,
                Phases = taskPhases.AsReadOnly()
            });
        }
        foreach (var phase in phases) phase.Unassigned = overall.Total - phase.Counts.Total;
        return new() { AsOfDate = today.Date, Overall = overall, Phases = phases, Tasks = tasks.AsReadOnly() };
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

    // Comparison dates are assessment evidence, never replacements for saved actual dates.
    private readonly record struct DeadlineAssessment(bool? IsOverdue, DateTime? ComparisonDate, bool UsesToday = false);

    private static DeadlineAssessment PhaseDeadlineResult(WBSTaskDetailDTO phase, DateTime today)
    {
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED || !HasDate(phase.PlanEndDate)) return default;
        if (HasDate(phase.ActualEndDate))
            return new(phase.ActualEndDate!.Value.Date > phase.PlanEndDate!.Value.Date, phase.ActualEndDate.Value.Date);
        if (phase.TaskStatus == WBSDefaults.TASK_STATUS_IN_PROGRESS && HasDate(today))
            return new(today.Date > phase.PlanEndDate!.Value.Date, today.Date, true);
        return default;
    }

    private static bool HasDate(DateTime? date) => date.HasValue && date.Value.Date != DateTime.MinValue.Date;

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
