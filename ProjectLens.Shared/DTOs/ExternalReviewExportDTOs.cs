namespace ProjectLens.Shared.DTOs;

// An authorized snapshot, independent of register grouping, pagination and action grants.
public sealed record ExternalReviewExportRow(int Id, int ProjectId, string Team, string Project,
    string ReviewNo, DateOnly ReviewDate, string StandardReviewPhase, string ProjectPhase,
    string TaskName, string ResponsibleMember, string CategoryJa, string? CategoryEn,
    string? Review, string? Remark, int TaskDetailId);

public sealed record ExternalReviewExportData(ExternalReviewFilter Filter, string ProjectScope,
    string AppliedFilters, DateTimeOffset PreparedAt, IReadOnlyList<ExternalReviewExportRow> Rows)
{
    // Row 4 is the header; data starts at row 5.
    public const int MaximumRows = 1_048_572;
}
