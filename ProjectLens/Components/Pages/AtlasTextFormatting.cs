using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace ProjectLens.Components.Pages;

// Small, encoded inline formatter: model text never becomes arbitrary HTML.
public static class AtlasTextFormatting
{
    private static readonly Regex Inline = new(@"`(?<code>[^`\r\n]+)`|\[(?<label>[^\]\r\n]+)\]\((?<url>[^)\r\n]+)\)|\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*\r\n]+)\*",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
    public static string Render(string? text) => Render(text, 0);

    // Copy the visible answer, not Markdown destinations containing routing IDs.
    public static string ToPlainText(string? text) => System.Net.WebUtility.HtmlDecode(
        Regex.Replace(Render(text), "<[^>]+>", "", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)));

    private static string Render(string? text, int depth)
    {
        text = (text ?? "").Replace(@"\(", "(").Replace(@"\)", ")");
        var result = new StringBuilder();
        var position = 0;
        foreach (Match match in Inline.Matches(text))
        {
            result.Append(HtmlEncoder.Default.Encode(text[position..match.Index]));
            if (match.Groups["code"].Success) Append("code", match.Groups["code"].Value);
            else if (match.Groups["bold"].Success) AppendFormatted("strong", match.Groups["bold"].Value);
            else if (match.Groups["italic"].Success) AppendFormatted("em", match.Groups["italic"].Value);
            else
            {
                var label = depth < 8 ? Render(match.Groups["label"].Value, depth + 1)
                    : HtmlEncoder.Default.Encode(match.Groups["label"].Value);
                // JSON-style escaping sometimes survives in model Markdown.
                // Canonicalize escaped slashes, then apply the same read-path allowlist.
                var url = match.Groups["url"].Value.Trim().Replace(@"\/", "/");
                if (SafeUrl(url)) result.Append("<a class=\"atlas-inline-link\" href=\"").Append(HtmlEncoder.Default.Encode(url)).Append("\">").Append(label).Append("</a>");
                else result.Append(label);
            }
            position = match.Index + match.Length;
        }
        return result.Append(HtmlEncoder.Default.Encode(text[position..])).ToString();
        void Append(string tag, string value) => result.Append('<').Append(tag).Append('>').Append(HtmlEncoder.Default.Encode(value)).Append("</").Append(tag).Append('>');
        void AppendFormatted(string tag, string value) => result.Append('<').Append(tag).Append('>')
            .Append(depth < 8 ? Render(value, depth + 1) : HtmlEncoder.Default.Encode(value)).Append("</").Append(tag).Append('>');
    }
    private static bool SafeUrl(string value)
    {
        if (value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || value.Contains('\\')) return false;
        if (Regex.IsMatch(value, @"^(/task-details|/projects/[1-9]\d*|/external-review|/organization-configuration|/holidays)(\?[^#]*)?(#.*)?$", RegexOptions.CultureInvariant)) return true;
        return false;
    }
}
