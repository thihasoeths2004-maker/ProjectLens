namespace ProjectLens.Shared.Exceptions;

// Field names match the finding editor model so save failures can stay beside their inputs.
public enum ExternalReviewField
{
    ReviewNo, ReviewDate, ReviewPhaseId, ProjectPhaseId, TaskDetailId, MemberId, CategoryId, ReviewPoint, Remark
}

public class ExternalReviewValidationException(ExternalReviewField field, string message, Exception? inner = null)
    : InvalidOperationException(message, inner)
{
    public ExternalReviewField Field { get; } = field;
}
