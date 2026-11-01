namespace ProjectLens.Shared.Exceptions;

// Let editors attach both preflight and database uniqueness failures to Review No.
public sealed class DuplicateExternalReviewNumberException(Exception? inner = null)
    : ExternalReviewValidationException(ExternalReviewField.ReviewNo, "This Review No already exists in the selected project.", inner)
{
}
