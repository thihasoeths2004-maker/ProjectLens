using System.ComponentModel.DataAnnotations;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.ExternalReview.Models;

// Validate form input without exposing persistence entities to the page.
public sealed class ExternalReviewEditModel
{
    [Range(1, int.MaxValue, ErrorMessage = "Select a standard review phase.")] public int ReviewPhaseId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a project phase.")] public int ProjectPhaseId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a task.")] public int TaskDetailId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Assign a responsible member to the selected task first.")] public int MemberId { get; set; }
    [Display(Name = "Review No"), Required, StringLength(50)] public string ReviewNo { get; set; } = "";
    [Display(Name = "Review date"), Required] public DateTime? ReviewDate { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select one category.")] public int CategoryId { get; set; }
    [Display(Name = "Review"), StringLength(2000)] public string? ReviewPoint { get; set; }
    [StringLength(2000)] public string? Remark { get; set; }

    public ExternalReviewSave Request(int projectId, ExternalReviewRow? original) => new(projectId, original?.Id,
        TaskDetailId, CategoryId, MemberId, ReviewNo, DateOnly.FromDateTime(ReviewDate!.Value), ReviewPoint, Remark, original?.RowVersion ?? []);
}
