using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ProjectLens.Infrastructure.Services.Copilot;

// The model selects a short reference; the server owns the actual destination.
// Instances live for one answer only and receive links from authorized tools.
internal sealed class AtlasResultLinks
{
    private readonly Dictionary<string,string> destinations = [];
    private readonly Dictionary<string,string> references = [];
    private readonly object gate = new();
    private static readonly Regex MarkdownLink = new(@"\[(?<label>[^\]\r\n]+)\]\((?<url>[^)\r\n]+)\)",
        RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));

    internal string ForModel(string json)
    {
        lock (gate)
        {
        var root = JsonNode.Parse(json);
        void Replace(JsonNode? node)
        {
            if (node is JsonObject obj)
            {
                if (obj["SourceUrl"] is JsonValue value && value.TryGetValue<string>(out var url) && IsReadLink(url))
                {
                    if (!references.TryGetValue(url, out var reference))
                    {
                        reference = $"atlas-link:{references.Count + 1}";
                        references[url] = reference;
                        destinations[reference] = url;
                    }
                    obj["SourceUrl"] = reference;
                }
                foreach (var child in obj.ToArray()) Replace(child.Value);
            }
            else if (node is JsonArray array) foreach (var child in array) Replace(child);
        }
        Replace(root);
        return root?.ToJsonString() ?? "{}";
        }
    }

    internal string Resolve(string answer)
    {
        lock (gate)
        {
        var resolved = MarkdownLink.Replace(answer, match =>
        {
            var url = match.Groups["url"].Value.Trim().Replace(@"\/", "/");
            if (destinations.TryGetValue(url, out var exact))
                return $"[{match.Groups["label"].Value}]({exact})";
            // Retain an exact, already authorized read link from conversation text.
            // A guessed URL or an unknown reference becomes plain visible text.
            return references.ContainsKey(url) ? $"[{match.Groups["label"].Value}]({url})" : match.Groups["label"].Value;
        });
        return Regex.Replace(resolved, @"atlas-link:\d+", "Link unavailable.", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
    }

    private static bool IsReadLink(string url) => !url.Contains('\\') && !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) &&
        Regex.IsMatch(url, @"^(/task-details|/projects/[1-9]\d*|/external-review|/organization-configuration|/holidays)(\?[^#]*)?(#.*)?$", RegexOptions.CultureInvariant);
}
