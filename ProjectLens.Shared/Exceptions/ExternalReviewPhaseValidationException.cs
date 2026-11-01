namespace ProjectLens.Shared.Exceptions;

public sealed class ExternalReviewPhaseValidationException(string field, string message) : InvalidOperationException(message)
{
    public string Field { get; } = field;
}
