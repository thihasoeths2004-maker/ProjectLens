namespace ProjectLens.Domain.Entities;

public class ExternalReviewPhaseMapping
{
    public int Id { get; set; }
    public int ProjectPhaseId { get; set; }
    public int ReviewPhaseId { get; set; }

    public DateTime CreatedAt { get; set; }
    public int CreatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public ProjectPhase ProjectPhase { get; set; } = null!;
    public ExternalReviewPhase ReviewPhase { get; set; } = null!;
    public ICollection<ExternalReview> Reviews { get; set; } = new List<ExternalReview>();
}
