using ProjectLens.Shared.Services;
namespace ProjectLens.Shared.DTOs;

// Keep report filters and write requests independent of tracked database entities.
public enum ExternalReviewInterval { Monthly, Weekly }
public enum ExternalReviewScope { Working, History, Preparation }
public sealed record ExternalReviewProject(int Id, string Name, int TeamId);
public sealed record ExternalReviewAccess(bool IsAdministrator, IReadOnlyList<ExternalReviewProject> Projects);
public sealed record ExternalReviewPermissions(bool View, bool Add, bool Edit, bool Delete, bool Setup = false, bool ManageCategories = false, bool ManageMappings = false, string? ReadOnlyReason = null)
{
    public static ExternalReviewPermissions None { get; } = new(false, false, false, false);
}
public sealed record ExternalReviewPhaseOption(int Id, string Name, int SortOrder, bool IsActive,
    string Code = "", string? ReportLabel = null, string? Color = null, string? AutomaticColor = null, byte[]? RowVersion = null);
public sealed record ExternalReviewPhaseSave(int? Id, string Code, string Name, string? ReportLabel,
    int SortOrder, bool IsActive, string? Color, byte[] RowVersion);
public sealed record ExternalReviewPhaseOrderSave(int Id, byte[] RowVersion);
public sealed record ExternalReviewCategoryOrderSave(int Id, byte[] RowVersion);
public sealed record ExternalReviewCategoryOption(int Id, int ReviewPhaseId, string Code, string PrimaryName,
    string? SecondaryName, int SortOrder, bool IsActive, byte[] RowVersion);
public sealed record ExternalReviewChildOption(int Id, string Name, int? ReviewPhaseId, byte[] RowVersion, int FindingCount = 0);
public sealed record ExternalReviewMappingSave(int ProjectPhaseId, int? ReviewPhaseId, byte[] RowVersion);
public sealed record ExternalReviewTaskOption(int Id, string Name, int ProjectPhaseId, int? StaffId);
public sealed record ExternalReviewMemberOption(int Id, string Name);
public sealed record ExternalReviewLookups(IReadOnlyList<ExternalReviewPhaseOption> Phases,
    IReadOnlyList<ExternalReviewCategoryOption> Categories, IReadOnlyList<ExternalReviewChildOption> Children,
    IReadOnlyList<ExternalReviewTaskOption> Tasks, IReadOnlyList<ExternalReviewMemberOption> Members)
{
    public bool TasksRestrictedToAssignee { get; init; }
}
public sealed record ExternalReviewFindingActions(bool Edit, bool Delete)
{
    public static ExternalReviewFindingActions None { get; } = new(false, false);
}
public sealed record ExternalReviewDrill(DateOnly Start, DateOnly End, int? ReviewPhaseId = null, int? CategoryId = null);
public sealed record ExternalReviewFilter(int ProjectId, DateOnly Start, DateOnly End,
    int? ReviewPhaseId = null, int? ProjectPhaseId = null, string Search = "", ExternalReviewDrill? Drill = null, ProjectLifecycleView? Lifecycle = null, ExternalReviewScope? Scope = null);
// Keep the server sort contract independent of Radzen and limited to supported group columns.
public enum ExternalReviewGroupSort { ReviewDate, ProjectName, TaskName, ChildPhaseName, Total }
public enum ExternalReviewFindingSort { ReviewNo, ReviewDate, TaskName, ChildPhaseName, CategoryJa, ReviewPoint, Remark }
public sealed record ExternalReviewPageRequest(ExternalReviewFilter Filter, bool Grouped = true, int Skip = 0, int Take = 10)
{
    public ExternalReviewGroupSort GroupSort { get; init; } = ExternalReviewGroupSort.ReviewDate;
    public bool GroupSortDescending { get; init; } = true;
    public ExternalReviewFindingSort FindingSort { get; init; } = ExternalReviewFindingSort.ReviewDate;
    public bool FindingSortDescending { get; init; } = true;
}

public sealed record ExternalReviewRow(int Id, int ProjectId, string ProjectName, int TaskDetailId, string TaskName,
    int ProjectPhaseId, string ChildPhaseName, int ReviewPhaseId, string ReviewPhaseName,
    int ReviewPhaseCategoryId, string CategoryJa, string? CategoryEn, int MemberId, string MemberName,
    string ReviewNo, DateOnly ReviewDate, string? ReviewPoint, string? Remark, byte[] RowVersion)
{
    public ExternalReviewFindingActions Actions { get; init; } = ExternalReviewFindingActions.None;
}
public sealed record ExternalReviewGroup(DateOnly ReviewDate, int ProjectId, string ProjectName,
    int TaskDetailId, string TaskName, string ChildPhaseName, string ReviewPhaseName, string MemberName,
    IReadOnlyList<ExternalReviewRow> Findings)
{
    public int Total => Findings.Count;
    public string ReviewNumbers => string.Join(", ", Findings.Select(x => x.ReviewNo).Order(StringComparer.OrdinalIgnoreCase));
}
public sealed record ExternalReviewPage(int Count, IReadOnlyList<ExternalReviewRow> Rows, IReadOnlyList<ExternalReviewGroup> Groups)
{
    // Empty results distinguish a new project from reviews hidden by report filters.
    public bool HasProjectReviews { get; init; } = true;
    public IReadOnlyDictionary<int, ExternalReviewPermissions> ProjectPermissions { get; init; } = new Dictionary<int, ExternalReviewPermissions>();
}
public sealed record ExternalReviewSave(int ProjectId, int? Id, int TaskDetailId, int CategoryId, int MemberId,
    string ReviewNo, DateOnly ReviewDate, string? ReviewPoint, string? Remark, byte[] RowVersion);

// Daily aggregates are the only facts needed to calculate either reporting interval.
public sealed record ExternalReviewDailyCount(DateOnly Date, int ReviewPhaseId, int CategoryId, int Count);
public sealed record ExternalReviewPeriod(DateOnly Start, DateOnly End, string Label, bool IsPartial,
    int Total, IReadOnlyDictionary<int, int> MotherCounts, IReadOnlyDictionary<int, int> CategoryCounts);
public sealed record ExternalReviewSummary(int Total, int TaskCount, int MemberCount, ExternalReviewInterval Interval,
    IReadOnlyList<ExternalReviewPeriod> Periods, IReadOnlyList<ExternalReviewPhaseOption> Phases,
    IReadOnlyList<ExternalReviewCategoryOption> Categories);
public sealed record ExternalReviewCategorySave(int? Id, int ReviewPhaseId, string Code, string PrimaryName,
    string? SecondaryName, int SortOrder, bool IsActive, byte[] RowVersion);
