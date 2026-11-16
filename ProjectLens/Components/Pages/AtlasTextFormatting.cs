using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace ProjectLens.Components.Pages;

// Small, encoded inline formatter: model text never becomes arbitrary HTML.
public static class AtlasTextFormatting
{
    private static readonly Regex Inline = new(@"`(?<code>[^`\r\n]+)`|\[(?<label>[^\]\r\n]+)\]\((?<url>[^)\r\n]+)\)|\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*\r\n]+)\*",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
    public static string Render(string? text)
    {
        text = (text ?? "").Replace(@"\(", "(").Replace(@"\)", ")");
        var result = new StringBuilder();
        var position = 0;
        foreach (Match match in Inline.Matches(text))
        {
            result.Append(HtmlEncoder.Default.Encode(text[position..match.Index]));
            if (match.Groups["code"].Success) Append("code", match.Groups["code"].Value);
            else if (match.Groups["bold"].Success) Append("strong", match.Groups["bold"].Value);
            else if (match.Groups["italic"].Success) Append("em", match.Groups["italic"].Value);
            else
            {
                var label = HtmlEncoder.Default.Encode(match.Groups["label"].Value);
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
    }
    private static bool SafeUrl(string value)
    {
        if (value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || value.Contains('\\')) return false;
        if (Regex.IsMatch(value, @"^(/task-details|/projects/[1-9]\d*|/external-review|/holidays)(\?[^#]*)?(#.*)?$", RegexOptions.CultureInvariant)) return true;
        return false;
    }
}
