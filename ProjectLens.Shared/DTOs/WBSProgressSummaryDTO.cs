namespace ProjectLens.Shared.DTOs;

public sealed class WBSProgressSummaryDTO
{
    public DateTime AsOfDate { get; init; }
    public WBSProgressCountsDTO Overall { get; init; } = new();
    public IReadOnlyList<WBSPhaseProgressDTO> Phases { get; init; } = [];
    public IReadOnlyList<WBSProgressTaskDTO> Tasks { get; init; } = [];
}

public sealed class WBSPhaseProgressDTO
{
    public int ProjectPhaseId { get; init; }
    public string Name { get; init; } = "";
    public WBSProgressCountsDTO Counts { get; init; } = new();
    public int Unassigned { get; internal set; }
}

public sealed class WBSProgressCountsDTO
{
    public int Total { get; internal set; }
    public int NotStarted { get; internal set; }
    public int InProgress { get; internal set; }
    public int Completed { get; internal set; }
    public int OnHold { get; internal set; }
    public int Cancelled { get; internal set; }
    public int Unknown { get; internal set; }
    public int Overdue { get; internal set; }
    public int DeadlineOverdue { get; internal set; }
    public int DeadlineAssessed { get; internal set; }
    public int DeadlineCancelled { get; internal set; }
    public int DeadlinePending => Total - DeadlineAssessed - DeadlineCancelled;
    public decimal CompletionPercent => Total == 0 ? 0 : decimal.Round(100m * Completed / Total, 1);
}
