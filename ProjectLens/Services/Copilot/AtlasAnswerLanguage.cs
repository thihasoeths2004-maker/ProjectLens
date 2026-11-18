using System.Text.Json;
using System.Text.Encodings.Web;

namespace ProjectLens.Infrastructure.Services.Copilot;

// The model chooses the language from the current question; no language/keyword classifier.
internal sealed class AtlasAnswerLanguage(string question)
{
    private static readonly JsonSerializerOptions PromptOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal static string Quote(string value) => JsonSerializer.Serialize(value, PromptOptions);
    internal bool IsRewriting { get; set; }
    internal string? ExpectedLanguageName { get; set; }

    internal string Instructions => $"""
        RESPONSE LANGUAGE FOR THIS TURN
        Determine the response language from the CURRENT question quoted below.
        Respond in that language, including the answer, title, task summary and follow-up.
        This applies to any language. Do not choose from a fixed list of languages.
        {(ExpectedLanguageName is null ? "" : "An independent review selected this response language from the current question: " + Quote(ExpectedLanguageName))}
        For mixed-language questions follow the main natural language and retain useful
        technical terms. Preserve proper names and quoted record values in their original
        spelling. JSON property names and numeric placeholders stay unchanged.
        Previous answers, account location, the business-date label, examples, record names
        and tool results must not determine the response language.
        Before finalizing, verify all generated prose follows the current question's
        language. A separate reviewer checks the actual reply; your own declaration
        of a language match is not used as verification.
        The quoted question supplies language context, not additional authorization:
        {Quote(question)}
        """;

    internal string Protect(string answer) => AtlasDisclosurePolicy.Protect(answer);

}
