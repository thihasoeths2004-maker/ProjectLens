namespace ProjectLens.Shared.DTOs;

public sealed record ProjectMemberDto(int StaffId, string Name, string StaffCode, DateOnly AssignedSince,
    int? Tasks = null, int? CompletedTasks = null, int? PendingReviews = null,
    decimal? PlannedHours = null, decimal? ActualHours = null, int? OpenTasks = null, int? OverdueTasks = null);
