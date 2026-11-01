using System.Globalization;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

// Persist each automatic assignment; the ID fallback also supports pre-configuration records.
public static class ExternalReviewPhaseColors
{
    public static IReadOnlyList<string> Palette { get; } = Array.AsReadOnly(new[]
    {
        "#1C61D2", "#5141D8", "#44AE55", "#F59E0B", "#118577", "#C14C8A",
        "#A46532", "#317F9E", "#8270B8", "#A84247", "#687D32", "#586A89"
    });

    public static bool IsHex(string? value) => value is { Length: 7 } && value[0] == '#' &&
        value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
    public static string Resolve(ExternalReviewPhaseOption phase) => Resolve(phase.Id, phase.Color, phase.AutomaticColor);
    public static string Resolve(int id, string? custom = null, string? automatic = null) =>
        IsHex(custom) ? custom!.ToUpperInvariant() : IsHex(automatic) ? automatic!.ToUpperInvariant() : Candidate(Math.Max(0, id - 1));
    public static string NextAvailable(IEnumerable<string> used)
    {
        var taken = used.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; ; index++)
        {
            var candidate = Candidate(index);
            if (!taken.Contains(candidate)) return candidate;
        }
    }
    private static string Candidate(int index)
    {
        if (index < Palette.Count) return Palette[index];
        // Golden-angle hues avoid repeating the short palette for additional phases.
        var hue = (index * 137.50776405) % 360 / 60;
        const double chroma = .56;
        var x = chroma * (1 - Math.Abs(hue % 2 - 1));
        var (r, g, b) = (int)hue switch
        {
            0 => (chroma, x, 0d), 1 => (x, chroma, 0d), 2 => (0d, chroma, x),
            3 => (0d, x, chroma), 4 => (x, 0d, chroma), _ => (chroma, 0d, x)
        };
        const double offset = .18;
        return string.Create(CultureInfo.InvariantCulture, $"#{(int)Math.Round((r + offset) * 255):X2}{(int)Math.Round((g + offset) * 255):X2}{(int)Math.Round((b + offset) * 255):X2}");
    }
}
