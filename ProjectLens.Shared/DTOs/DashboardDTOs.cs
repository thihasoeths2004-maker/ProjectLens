namespace ProjectLens.Shared.DTOs;

public enum DashboardTaskFilter { Overdue, Upcoming, Completed, EffortOverrun }
public sealed record DashboardProjectOption(int Id, string Name, bool Projects, bool Tasks, bool Progress, bool Reviews);
public sealed record DashboardAccess(IReadOnlyList<DashboardProjectOption> Projects);
public sealed record DashboardRequest(int ProjectId = 0, int ProjectPage = 0, bool Upcoming = false);
public sealed record DashboardProjectSummary(int Id, string Name, int Total, int Completed, int Overdue,
    int Unassessed, decimal CompletionPercent, DateTime? NextDeadline, bool CanOpenProject);
public sealed record DashboardTaskSummary(int ProjectId, int TaskId, string ProjectName, string Name,
    string Assignees, DateTime? Due, decimal OverrunHours, string Status);
public sealed record DashboardDelivery(DateOnly AsOf, DateTimeOffset UpdatedAt, int ActiveProjects,
    int TaskProjects, int TotalTasks, int CompletedTasks, int OverdueTasks, int UpcomingTasks, int OverrunTasks,
    decimal OverrunHours, int UnassessedTasks, int ProjectCount, IReadOnlyList<DashboardProjectSummary> Projects,
    int AttentionCount, IReadOnlyList<DashboardTaskSummary> Attention);
public sealed record DashboardTaskPage(int Count, IReadOnlyList<DashboardTaskSummary> Tasks);
public sealed record DashboardCategory(int Id, string Name, string Japanese, int Count);
public sealed record DashboardReviewPeriod(DateOnly Start, DateOnly End, int Count);
public sealed record DashboardReviews(DateOnly Start, DateOnly End, DateTimeOffset UpdatedAt, int ProjectCount,
    int Findings, int TasksWithFindings, IReadOnlyList<DashboardCategory> Categories, IReadOnlyList<DashboardReviewPeriod> Periods);
