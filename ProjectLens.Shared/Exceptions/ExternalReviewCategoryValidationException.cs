namespace ProjectLens.Shared.Exceptions;

public enum ExternalReviewCategoryField { Code, NameJa, NameEn, SortOrder }

public sealed class ExternalReviewCategoryValidationException(ExternalReviewCategoryField field, string message)
    : InvalidOperationException(message)
{
    public ExternalReviewCategoryField Field { get; } = field;
}
