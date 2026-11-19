using System.Text.Encodings.Web;
using System.Text.Json;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal sealed record AtlasHistoryEntry(string Role, string Content);

internal static class AtlasConversationHistory
{
    internal const int MaxCharacters = 6_000;
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string Build(IEnumerable<AtlasHistoryEntry> entries)
    {
        var selected = entries.Where(e => e is not null && e.Role is "user" or "assistant" && !string.IsNullOrWhiteSpace(e.Content))
            .TakeLast(12).Select(e => e with { Content = Abbreviate(e.Content, 2_500) }).ToList();
        while (selected.Count > 0)
        {
            var json = JsonSerializer.Serialize(selected, Options);
            if (json.Length <= MaxCharacters) return json;
            if (selected.Count > 1) selected.RemoveAt(0);
            else selected[0] = selected[0] with { Content = Abbreviate(selected[0].Content, Math.Max(20, selected[0].Content.Length * 3 / 4)) };
        }
        return "";
    }

    internal static string Bound(string? history)
    {
        if (string.IsNullOrWhiteSpace(history)) return "";
        try { return Build(JsonSerializer.Deserialize<List<AtlasHistoryEntry>>(history) ?? []); }
        catch (JsonException) { return Build([new("assistant", history)]); }
    }

    private static string Abbreviate(string text, int max)
    {
        if (text.Length <= max) return text;
        const string separator = "\n[…]\n";
        var head = (max - separator.Length) * 2 / 3;
        var tailStart = text.Length - (max - separator.Length - head);
        if (head > 0 && char.IsHighSurrogate(text[head - 1])) head--;
        if (tailStart < text.Length && char.IsLowSurrogate(text[tailStart])) tailStart++;
        return text[..head] + separator + text[tailStart..];
    }
}
