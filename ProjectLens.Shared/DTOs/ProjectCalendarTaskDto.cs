namespace ProjectLens.Shared.DTOs;

public sealed record ProjectCalendarTaskDto(int TaskId, int ProjectPhaseId, string Name, string Phase,
    byte Status, bool AssignedToMe, bool ReviewByMe, DateTime? PlannedStart, DateTime? PlannedEnd,
    DateTime? ActualStart, DateTime? ActualEnd, string? Remark, string? Assignee = null);
