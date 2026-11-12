namespace ProjectLens.Shared.Exceptions;

public enum ExternalReviewCategoryField { Code, PrimaryName, SecondaryName, SortOrder }

public sealed class ExternalReviewCategoryValidationException(ExternalReviewCategoryField field, string message)
    : InvalidOperationException(message)
{
    public ExternalReviewCategoryField Field { get; } = field;
}
