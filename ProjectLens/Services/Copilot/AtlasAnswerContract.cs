using System.Text.Json;
using System.Globalization;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Validate response structure, not the wording or intent of the user's question.
internal static class AtlasAnswerContract
{
    internal static string? Problem(string answer)
    {
        try
        {
            using var document = JsonDocument.Parse(answer);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) ||
                type.ValueKind != JsonValueKind.String || type.GetString() is not ("text" or "task_list"))
                return "Return one JSON object with type text or task_list.";
            if (type.GetString() == "text" && (!root.TryGetProperty("text", out var text) ||
                text.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(text.GetString())))
                return "A text answer must contain the complete answer as Markdown in text.";
            if (type.GetString() == "task_list" && (!root.TryGetProperty("taskSummaryTemplate", out var template) ||
                template.ValueKind != JsonValueKind.String || !template.GetString()!.Contains("{total}", StringComparison.Ordinal)))
                return "A task_list needs a localized taskSummaryTemplate with the literal {total} placeholder for the authoritative count.";
            foreach (var field in new[] { "text", "title", "taskSummaryTemplate", "followUpQuestion" })
                if (root.TryGetProperty(field, out var visible) && visible.ValueKind == JsonValueKind.String &&
                    AtlasDisclosurePolicy.HasVisibleReference(visible.GetString()))
                    return "Replace visible internal record identifiers and bare application URLs with the authorized display names already returned. " +
                        "This applies to every record type and table header. Keep exact authorized links only as Markdown destinations, " +
                        "with names as labels. Preserve business counts, hours, dates and real task codes. Do not guess a missing name.";
            if (!root.TryGetProperty("followUpQuestion", out var question) ||
                !root.TryGetProperty("followUpOmissionReason", out var reason))
                return "Both followUpQuestion and followUpOmissionReason are required; the follow-up decision is missing.";
            if (question.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(question.GetString()))
                return reason.ValueKind == JsonValueKind.Null ? null : "Set followUpOmissionReason to null when a question is included.";
            if (question.ValueKind != JsonValueKind.Null)
                return "followUpQuestion must be a nonempty string or null.";
            return reason.ValueKind == JsonValueKind.String && reason.GetString() is
                "acknowledgement" or "minimal_requested" or "access_denied" or "clarification_needed"
                ? null : "A null followUpQuestion requires an allowed explicit followUpOmissionReason.";
        }
        catch (JsonException) { return "Return JSON, not bare Markdown or a code fence. Include the answer and follow-up decision."; }
    }

    internal static async Task<string> CompleteAsync(string answer, AtlasAnswerLanguage language,
        Func<string, Task<string>> revise, Func<string, Task<AtlasLanguageReview>>? verifyLanguage = null)
    {
        // At most two bounded model revisions. There is no canned follow-up fallback.
        for (var attempt = 0; attempt <= 2; attempt++)
        {
            var problem = Problem(answer);
            if (problem is null && verifyLanguage is not null)
            {
                var review = await verifyLanguage(answer);
                language.ExpectedLanguageName = review.ExpectedLanguage;
                if (!review.Matches)
                    problem = "An independent language review rejected the reply. Rewrite ALL generated prose in " + AtlasAnswerLanguage.Quote(review.ExpectedLanguage) + "; preserve facts and proper names.";
            }
            if (problem is null) return answer;
            if (attempt == 2) throw new AtlasAnswerPreparationException();
            answer = await revise($"""
                Finalize your previous answer using the already returned facts. Do not call tools,
                change counts, invent facts, or execute a proposed next step.
                Response validation: {problem}
                Return the complete answer in the required JSON format, with followUpQuestion and
                followUpOmissionReason. Choose a useful question yourself from this conversation
                and the supported capabilities. Use an omission reason only when its exception
                actually applies; a short factual question alone is not a request for minimal output.
                {AtlasPrompts.ConversationStyle}
                {language.Instructions}
                """) ?? "";
        }
        throw new AtlasAnswerPreparationException();
    }

    internal static string Compose(string body, string? followUpQuestion) =>
        string.IsNullOrWhiteSpace(followUpQuestion) ? body : $"{body.TrimEnd()}\n\n{followUpQuestion.Trim()}";

    internal static string FillTaskSummary(string template, int? total, int offset, int loaded, string? project)
    {
        string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
        var first = loaded > 0 ? Math.Max(0, offset) + 1 : 0;
        return template.Replace("{total}", total.HasValue ? Number(total.Value) : "?", StringComparison.Ordinal)
            .Replace("{from}", Number(first), StringComparison.Ordinal)
            .Replace("{to}", Number(Math.Max(0, offset) + loaded), StringComparison.Ordinal)
            .Replace("{loaded}", Number(loaded), StringComparison.Ordinal)
            .Replace("{project}", project ?? "", StringComparison.Ordinal);
    }
}
