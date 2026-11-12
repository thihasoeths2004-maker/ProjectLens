namespace ProjectLens.Shared.DTOs;

public class WBSRowUpdateRequestDTO
{
    public int ProjectId { get; set; }
    public int TaskId { get; set; }
    public string? OriginalTaskName { get; set; }
    public string? TaskName { get; set; }
    public List<WBSPhaseUpdateDTO> Phases { get; set; } = new();
}

public class WBSPhaseUpdateDTO
{
    public int? TaskDetailId { get; set; }
    public bool IsNew { get; set; }
    public bool IsRemoved { get; set; }
    public int ProjectPhaseId { get; set; }
    public WBSPhaseValuesDTO Original { get; set; } = new();
    public WBSPhaseValuesDTO Values { get; set; } = new();
}

public class WBSRowSaveResultDTO
{
    public Dictionary<int, int> TaskDetailIds { get; set; } = new();
    public HashSet<int> RemovedPhaseIds { get; set; } = new();
}

public class WBSPhaseValuesDTO
{
    public int? AssigneeId { get; set; }
    public int? InternalReviewerId { get; set; }
    public DateTime? PlanStartDate { get; set; }
    public DateTime? PlanEndDate { get; set; }
    public DateTime? ActualStartDate { get; set; }
    public DateTime? ActualEndDate { get; set; }
    public decimal? PlanManHour { get; set; }
    public decimal? ActualManHour { get; set; }
    public byte? TaskStatus { get; set; }
    public string? Remark { get; set; }
    public Dictionary<int, string?> CustomValues { get; set; } = new();
}
