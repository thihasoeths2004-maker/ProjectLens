namespace ProjectLens.Shared.DTOs;

public enum WBSProgressCategory
{
    Completed, InProgress, NotStarted, OnHold, Cancelled, Unknown, ManHourOverrun, DeadlineOverdue
}

public sealed record WBSProgressTaskSelection(WBSProgressCategory Category, int? ProjectPhaseId = null);

// Read-only assessments from the same saved snapshot and calculation as the counters.
public sealed class WBSProgressTaskDTO
{
    public int TaskId { get; init; }
    public string TaskName { get; init; } = "";
    public byte? Status { get; init; }
    public bool HasManHourOverrun { get; init; }
    public bool? IsDeadlineOverdue { get; init; }
    public DateTime? PlannedDeliveryDate { get; init; }
    public DateTime? ActualDeliveryDate { get; init; }
    public DateTime? DeadlineComparisonDate { get; init; }
    public bool UsesTodayForDeadline { get; init; }
    public IReadOnlyList<WBSProgressTaskPhaseDTO> Phases { get; init; } = [];
}

public sealed class WBSProgressTaskPhaseDTO
{
    public int ProjectPhaseId { get; init; }
    public string Name { get; init; } = "";
    public string? AssigneeName { get; init; }
    public byte? Status { get; init; }
    public bool HasManHourOverrun { get; init; }
    public bool? IsDeadlineOverdue { get; init; }
    public decimal? PlanManHour { get; init; }
    public decimal? ActualManHour { get; init; }
    public DateTime? PlanEndDate { get; init; }
    public DateTime? ActualEndDate { get; init; }
    public DateTime? DeadlineComparisonDate { get; init; }
    public bool UsesTodayForDeadline { get; init; }
}
