namespace ProjectLens.Domain.Entities;

// One row represents one numbered finding, not a grouped Excel report row.
public class ExternalReview
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public int TaskDetailId { get; set; }
    public int ProjectPhaseId { get; set; }
    public int ReviewPhaseId { get; set; }
    public int ReviewPhaseCategoryId { get; set; }
    public int MemberId { get; set; }
    public string ReviewNo { get; set; } = string.Empty;
    public DateOnly ReviewDate { get; set; }
    public string? ReviewPoint { get; set; }
    public string? Remark { get; set; }

    public DateTime CreatedAt { get; set; }
    public int CreatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public Project Project { get; set; } = null!;
    public TaskDetail TaskDetail { get; set; } = null!;
    public ProjectPhase ProjectPhase { get; set; } = null!;
    public ExternalReviewPhaseMapping PhaseMapping { get; set; } = null!;
    public ExternalReviewPhaseCategory ReviewPhaseCategory { get; set; } = null!;
    public Staff Member { get; set; } = null!;
}
