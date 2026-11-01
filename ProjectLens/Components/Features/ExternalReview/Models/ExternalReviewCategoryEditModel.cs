using System.ComponentModel.DataAnnotations;

namespace ProjectLens.Components.Features.ExternalReview.Models;

public sealed class ExternalReviewCategoryEditModel
{
    [Required(ErrorMessage = "Enter a category code.")]
    [StringLength(50, ErrorMessage = "Category code must contain at most 50 characters.")]
    [RegularExpression(@"[\u0000-\u007F]+", ErrorMessage = "Use an ASCII category code; Japanese belongs in the display name.")]
    public string Code { get; set; } = "";
    [Required(ErrorMessage = "Enter a Japanese name.")]
    [StringLength(200, ErrorMessage = "Japanese name must contain at most 200 characters.")]
    public string NameJa { get; set; } = "";
    [StringLength(300, ErrorMessage = "English name must contain at most 300 characters.")]
    public string? NameEn { get; set; }
    [Range(0, int.MaxValue, ErrorMessage = "Sort order must be zero or greater.")]
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
