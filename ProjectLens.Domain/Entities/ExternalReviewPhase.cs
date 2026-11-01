namespace ProjectLens.Domain.Entities;

public class ExternalReviewPhase
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ReportLabel { get; set; }
    public string? Color { get; set; }
    public string? AutomaticColor { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }
    public int? CreatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public ICollection<ExternalReviewPhaseCategory> Categories { get; set; } = new List<ExternalReviewPhaseCategory>();
    public ICollection<ExternalReviewPhaseMapping> PhaseMappings { get; set; } = new List<ExternalReviewPhaseMapping>();
}
