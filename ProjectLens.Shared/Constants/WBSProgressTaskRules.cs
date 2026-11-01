using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

// Compact facts can be aggregated in SQL or obtained from a saved WBS grid.
// Both paths use this assessment; no dashboard-specific interpretation of status/deadlines.
public sealed class WBSProgressTaskFacts
{
    public int ProjectId { get; init; }
    public int TaskId { get; init; }
    public int Count { get; init; }
    public int Unknown { get; init; }
    public int Completed { get; init; }
    public int Cancelled { get; init; }
    public int Running { get; init; }
    public int OnHold { get; init; }
    public int DeliveryCount { get; init; }
    public int PlannedCount { get; init; }
    public int DeliveredCount { get; init; }
    public int DeliveredWithDates { get; init; }
    public int OpenRunning { get; init; }
    public DateTime? PlannedEnd { get; init; }
    public DateTime? ActualEnd { get; init; }
    public bool HasHourOverrun { get; init; }
    public decimal OverrunHours { get; init; }

    public static WBSProgressTaskFacts FromPhases(IEnumerable<WBSTaskDetailDTO> source)
    {
        var phases = source.ToArray();
        var delivery = phases.Where(p => p.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED).ToArray();
        static bool Date(DateTime? value) => value.HasValue && value.Value.Date != DateTime.MinValue.Date;
        return new()
        {
            Count = phases.Length,
            Unknown = phases.Count(p => p.TaskStatus is null or > WBSDefaults.TASK_STATUS_CANCELLED),
            Completed = phases.Count(p => p.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED),
            Cancelled = phases.Count(p => p.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED),
            Running = phases.Count(p => p.TaskStatus == WBSDefaults.TASK_STATUS_IN_PROGRESS),
            OnHold = phases.Count(p => p.TaskStatus == WBSDefaults.TASK_STATUS_ON_HOLD),
            DeliveryCount = delivery.Length,
            PlannedCount = delivery.Count(p => Date(p.PlanEndDate)),
            DeliveredCount = delivery.Count(p => p.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED),
            DeliveredWithDates = delivery.Count(p => p.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED && Date(p.PlanEndDate) && Date(p.ActualEndDate)),
            OpenRunning = delivery.Count(p => p.TaskStatus == WBSDefaults.TASK_STATUS_IN_PROGRESS && !Date(p.ActualEndDate)),
            PlannedEnd = delivery.Where(p => Date(p.PlanEndDate)).Select(p => p.PlanEndDate!.Value.Date).Cast<DateTime?>().DefaultIfEmpty().Max(),
            ActualEnd = delivery.Where(p => Date(p.ActualEndDate)).Select(p => p.ActualEndDate!.Value.Date).Cast<DateTime?>().DefaultIfEmpty().Max(),
            HasHourOverrun = phases.Any(p => WBSProgressCalculator.IsOverdue(p, DateTime.MinValue)),
            OverrunHours = phases.Where(p => WBSProgressCalculator.IsOverdue(p, DateTime.MinValue)).Sum(p => p.ActualManHour!.Value - p.PlanManHour!.Value)
        };
    }
}

public sealed record WBSProgressTaskAssessment(byte? Status, bool? IsDeadlineOverdue, DateTime? ComparisonDate, bool UsesToday);

public static class WBSProgressTaskRules
{
    public static WBSProgressTaskAssessment Assess(WBSProgressTaskFacts facts, DateTime today)
    {
        byte? status = facts.Count == 0 || facts.Unknown > 0 ? null
            : facts.Completed == facts.Count ? WBSDefaults.TASK_STATUS_COMPLETED
            : facts.Cancelled == facts.Count ? WBSDefaults.TASK_STATUS_CANCELLED
            : facts.Running > 0 ? WBSDefaults.TASK_STATUS_IN_PROGRESS
            : facts.OnHold > 0 ? WBSDefaults.TASK_STATUS_ON_HOLD
            : facts.Completed > 0 ? WBSDefaults.TASK_STATUS_IN_PROGRESS
            : WBSDefaults.TASK_STATUS_NOT_STARTED;
        if (facts.DeliveryCount == 0 || facts.PlannedCount != facts.DeliveryCount || !facts.PlannedEnd.HasValue)
            return new(status, null, null, false);
        if (facts.DeliveredWithDates == facts.DeliveryCount && facts.ActualEnd.HasValue)
            return new(status, facts.ActualEnd.Value.Date > facts.PlannedEnd.Value.Date, facts.ActualEnd.Value.Date, false);
        if (status == WBSDefaults.TASK_STATUS_IN_PROGRESS && today.Date != DateTime.MinValue.Date &&
            facts.OpenRunning > 0 && facts.DeliveredCount == facts.DeliveredWithDates)
            return new(status, today.Date > facts.PlannedEnd.Value.Date, today.Date, true);
        return new(status, null, null, false);
    }
}
