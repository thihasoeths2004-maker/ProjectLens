using System.Globalization;
using System.Text.RegularExpressions;
using FastTextNet;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal sealed record AtlasDetectedLanguage(string Code, string Name);

// Fast path for confident predictions. Uncertain text still goes to the multilingual reviewer.
internal static class AtlasLocalLanguage
{
    private const string LabelPrefix = "__label__";
    private static readonly Lazy<FastTextModel> Model = new(() =>
    {
        using var stream = typeof(AtlasLocalLanguage).Assembly.GetManifestResourceStream("ProjectLens.Atlas.LanguageModel")
            ?? throw new InvalidOperationException("The Atlas language model is missing.");
        return FastTextModel.Load(stream);
    });

    private static readonly Regex NonProse = new(@"`[^`\r\n]*`|\[[^\]\r\n]+\]\([^\)\r\n]+\)|\{[a-zA-Z]+\}|https?://\S+|\b(?=[A-Za-z0-9_.+-]*\d)[A-Za-z][A-Za-z0-9_.+-]*\b",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    internal static AtlasDetectedLanguage? DetectQuestion(string question)
    {
        var code = Predict(Clean(question));
        if (code is null) return null;
        try { return new(code, CultureInfo.GetCultureInfo(code).EnglishName); }
        catch (CultureNotFoundException) { return new(code, code); }
    }

    internal static AtlasLanguageReview? Review(string answer, AtlasDetectedLanguage expected)
    {
        var matched = false;
        var uncertain = false;
        foreach (var field in AtlasLanguageAudit.ReadProse(answer).Values)
        {
            var text = Clean(field);
            if (LetterCount(text) < 12) continue;
            var code = Predict(text);
            if (code is null) uncertain = true;
            else if (code != expected.Code) return new(false, expected.Name);
            else matched = true;
        }
        return matched && !uncertain ? new(true, expected.Name) : null;
    }

    private static string Clean(string text) => Whitespace.Replace(NonProse.Replace(text, " "), " ").Trim();

    private static int LetterCount(string text)
    {
        var count = 0;
        foreach (var character in text.EnumerateRunes())
            if (System.Text.Rune.IsLetter(character)) count++;
        return count;
    }

    private static string? Predict(string text)
    {
        if (LetterCount(text) < 12) return null;
        var predictions = Model.Value.Predict(text, k: 2).ToArray();
        if (predictions.Length == 0 || predictions[0].Probability < 0.80f ||
            predictions.Length > 1 && predictions[0].Probability - predictions[1].Probability < 0.45f ||
            !predictions[0].Label.StartsWith(LabelPrefix, StringComparison.Ordinal)) return null;
        return predictions[0].Label[LabelPrefix.Length..];
    }
}
