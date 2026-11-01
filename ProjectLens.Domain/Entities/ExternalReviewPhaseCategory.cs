namespace ProjectLens.Domain.Entities;

public class ExternalReviewPhaseCategory
{
    public int Id { get; set; }
    public int ReviewPhaseId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameJa { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }
    public int CreatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public ExternalReviewPhase ReviewPhase { get; set; } = null!;
    public ICollection<ExternalReview> Reviews { get; set; } = new List<ExternalReview>();
}
