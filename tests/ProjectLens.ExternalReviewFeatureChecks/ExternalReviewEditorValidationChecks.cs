using Microsoft.AspNetCore.Components.Forms;
using ProjectLens.Components.Features.ExternalReview.Models;
using ProjectLens.Shared.Exceptions;

static class ExternalReviewEditorValidationChecks
{
    public static void Run(Action<bool, string> check)
    {
        var model = new ExternalReviewEditModel();
        var context = new EditContext(model);
        using var validation = new ExternalReviewEditorValidation(context);
        FieldIdentifier Field(ExternalReviewField field) => new(model, field.ToString());
        bool Has(ExternalReviewField field) => context.GetValidationMessages(Field(field)).Any();
        void Change(ExternalReviewField field) => context.NotifyFieldChanged(Field(field));
        void Error(ExternalReviewField field) => validation.ShowFieldError(new(field, "Server validation"));

        foreach (var field in Enum.GetValues<ExternalReviewField>())
            check(typeof(ExternalReviewEditModel).GetProperty(field.ToString()) != null, $"Server validation field {field} maps to an editor input");

        validation.ShowFieldError(new DuplicateExternalReviewNumberException());
        check(Has(ExternalReviewField.ReviewNo) && validation.GeneralError == null, "Duplicate Review No appears inline without a notification bar");
        check(context.FieldCssClass(Field(ExternalReviewField.ReviewNo)).Contains("invalid"), "Duplicate Review No remains invalid for the red border");
        Change(ExternalReviewField.Remark);
        check(Has(ExternalReviewField.ReviewNo), "Unrelated edits do not clear duplicate Review No validation");
        Change(ExternalReviewField.ReviewNo);
        check(!Has(ExternalReviewField.ReviewNo), "Changing Review No clears its server validation");

        // Each dependency clears only errors whose correction can depend on that input.
        foreach (var changed in new[] { ExternalReviewField.TaskDetailId, ExternalReviewField.ProjectPhaseId, ExternalReviewField.ReviewPhaseId, ExternalReviewField.ReviewDate })
        {
            Error(ExternalReviewField.MemberId);
            Error(ExternalReviewField.ReviewNo);
            Change(changed);
            check(!Has(ExternalReviewField.MemberId) && Has(ExternalReviewField.ReviewNo), $"Changing {changed} clears assignee errors and retains unrelated Review No errors");
        }
        Error(ExternalReviewField.CategoryId);
        Change(ExternalReviewField.Remark);
        check(Has(ExternalReviewField.CategoryId), "Unrelated edits retain category validation");
        Change(ExternalReviewField.ReviewPhaseId);
        check(!Has(ExternalReviewField.CategoryId), "Changing mother phase clears dependent category validation");
        Error(ExternalReviewField.ProjectPhaseId);
        Error(ExternalReviewField.TaskDetailId);
        Change(ExternalReviewField.ReviewPhaseId);
        check(!Has(ExternalReviewField.ProjectPhaseId) && !Has(ExternalReviewField.TaskDetailId), "Mother phase changes clear dependent child and task errors");

        foreach (var field in Enum.GetValues<ExternalReviewField>())
        {
            Error(field);
            Change(field);
            check(!Has(field), $"Changing {field} clears its own server error");
        }

        var annotations = new ValidationMessageStore(context);
        annotations.Add(Field(ExternalReviewField.ReviewNo), "Review No is required.");
        Error(ExternalReviewField.ReviewNo);
        Change(ExternalReviewField.ReviewNo);
        check(context.GetValidationMessages(Field(ExternalReviewField.ReviewNo)).SequenceEqual(["Review No is required."]), "Clearing server feedback preserves separate required-field validation");
        validation.ShowGeneralError("The finding could not be saved.");
        check(validation.GeneralError != null, "General save failures retain the notification bar");
        Change(ExternalReviewField.Remark);
        check(validation.GeneralError == null, "Editing the form clears stale general save notifications");
        validation.ShowGeneralError("Old notification");
        Error(ExternalReviewField.MemberId);
        check(validation.GeneralError == null && Has(ExternalReviewField.MemberId), "Field errors replace old notification feedback without duplication");
        validation.Dispose();
        Change(ExternalReviewField.TaskDetailId);
        check(Has(ExternalReviewField.MemberId), "Disposed editor feedback detaches its field-change handler");
    }
}
