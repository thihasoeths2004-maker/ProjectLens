using System.ComponentModel.DataAnnotations;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.ExternalReview.Models;

public sealed class ExternalReviewPhaseEditModel : IValidatableObject
{
    [Required, StringLength(50), RegularExpression(@"[\u0000-\u007F]+", ErrorMessage = "Use an ASCII code; Japanese belongs in the display name.")]
    public string Code { get; set; } = "";
    [Required, StringLength(200)] public string Name { get; set; } = "";
    [StringLength(50)] public string? ReportLabel { get; set; }
    [Range(0, int.MaxValue)] public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool CustomColor { get; set; }
    public string Color { get; set; } = ExternalReviewPhaseColors.Palette[0];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (CustomColor && !ExternalReviewPhaseColors.IsHex(Color))
            yield return new("Use a color in #RRGGBB format.", [nameof(Color)]);
    }
    public static ExternalReviewPhaseEditModel From(ExternalReviewPhaseOption phase) => new()
    {
        Code = phase.Code, Name = phase.Name, ReportLabel = phase.ReportLabel, SortOrder = phase.SortOrder,
        IsActive = phase.IsActive, CustomColor = phase.Color != null, Color = ExternalReviewPhaseColors.Resolve(phase)
    };
}
