using System.ComponentModel.DataAnnotations;

namespace ProjectLens.Components.Features.ExternalReview.Models;

public sealed class ExternalReviewCategoryEditModel
{
    [Required(ErrorMessage = "Enter a category code.")]
    [StringLength(50, ErrorMessage = "Category code must contain at most 50 characters.")]
    [RegularExpression(@"[\u0000-\u007F]+", ErrorMessage = "Use only ASCII characters in the category code.")]
    public string Code { get; set; } = "";
    [Required(ErrorMessage = "Enter a primary name.")]
    [StringLength(200, ErrorMessage = "Primary name must contain at most 200 characters.")]
    public string PrimaryName { get; set; } = "";
    [StringLength(300, ErrorMessage = "Secondary name must contain at most 300 characters.")]
    public string? SecondaryName { get; set; }
    public bool IsActive { get; set; } = true;
}
