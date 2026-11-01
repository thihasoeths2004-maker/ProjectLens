using Microsoft.AspNetCore.Components.Forms;
using ProjectLens.Shared.Exceptions;

namespace ProjectLens.Components.Features.ExternalReview.Models;

// Keep server field errors separate from general save failures and data-annotation messages.
public sealed class ExternalReviewEditorValidation : IDisposable
{
    private readonly EditContext context;
    private readonly ValidationMessageStore messages;
    private readonly HashSet<ExternalReviewField> fields = [];
    public string? GeneralError { get; private set; }
    public event Action? Changed;

    public ExternalReviewEditorValidation(EditContext context)
    {
        this.context = context;
        messages = new(context);
        context.OnFieldChanged += FieldChanged;
    }

    public void ShowFieldError(ExternalReviewValidationException error)
    {
        GeneralError = null;
        var field = new FieldIdentifier(context.Model, error.Field.ToString());
        messages.Clear(field);
        messages.Add(field, error.Message);
        fields.Add(error.Field);
        context.NotifyValidationStateChanged();
        Changed?.Invoke();
    }

    public void ShowGeneralError(string? message)
    {
        GeneralError = message;
        Changed?.Invoke();
    }

    // Cascading phase/task selections also invalidate errors on their dependent fields.
    public void ClearForField(string name)
    {
        var cleared = false;
        foreach (var field in fields.ToArray())
        {
            if (!DependsOn(field, name)) continue;
            messages.Clear(new FieldIdentifier(context.Model, field.ToString()));
            fields.Remove(field);
            cleared = true;
        }
        var hadGeneralError = GeneralError != null;
        GeneralError = null;
        if (cleared) context.NotifyValidationStateChanged();
        if (cleared || hadGeneralError) Changed?.Invoke();
    }

    private void FieldChanged(object? sender, FieldChangedEventArgs args)
    {
        if (ReferenceEquals(args.FieldIdentifier.Model, context.Model)) ClearForField(args.FieldIdentifier.FieldName);
    }

    private static bool DependsOn(ExternalReviewField field, string name) => field.ToString() == name || (field switch
    {
        ExternalReviewField.ProjectPhaseId => name == nameof(ExternalReviewEditModel.ReviewPhaseId),
        ExternalReviewField.TaskDetailId => name is nameof(ExternalReviewEditModel.ReviewPhaseId) or nameof(ExternalReviewEditModel.ProjectPhaseId),
        ExternalReviewField.MemberId => name is nameof(ExternalReviewEditModel.ReviewPhaseId) or nameof(ExternalReviewEditModel.ProjectPhaseId)
            or nameof(ExternalReviewEditModel.TaskDetailId) or nameof(ExternalReviewEditModel.ReviewDate),
        ExternalReviewField.CategoryId => name == nameof(ExternalReviewEditModel.ReviewPhaseId),
        _ => false
    });

    public void Dispose() => context.OnFieldChanged -= FieldChanged;
}
