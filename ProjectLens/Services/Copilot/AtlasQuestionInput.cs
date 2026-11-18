namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed class AtlasQuestionValidationException(bool tooLong) : ArgumentException(
    tooLong ? "Your question cannot exceed 8,000 characters." : "Please enter a question.")
{
    public bool TooLong { get; } = tooLong;
}

internal static class AtlasQuestionInput
{
    internal const int MaxQuestionCharacters = 8_000;

    internal static string Validate(string? question)
    {
        if (string.IsNullOrWhiteSpace(question)) throw new AtlasQuestionValidationException(false);
        if (question.Length > MaxQuestionCharacters) throw new AtlasQuestionValidationException(true);
        return question;
    }
}
