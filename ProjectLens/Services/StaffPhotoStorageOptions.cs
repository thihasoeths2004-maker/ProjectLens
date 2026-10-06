using System.Text.RegularExpressions;

namespace ProjectLens.Services;

public sealed class StaffPhotoStorageOptions
{
    public const string SectionName = "StaffPhotos";
    // Timestamp is UTC. The extension is derived from the validated image type.
    public string FileNameFormat { get; set; } = "{staffId}_profile_{timestamp}_{uniqueId}";

    public static bool IsValidFormat(string? format) =>
        format is not null && format.Length <= 80 &&
        Regex.Matches(format, "\\{staffId\\}").Count == 1 &&
        Regex.Matches(format, "\\{uniqueId\\}").Count == 1 &&
        Regex.Matches(format, "\\{timestamp\\}").Count <= 1 &&
        Regex.IsMatch(format, "\\A(?:[A-Za-z0-9_-]|\\{staffId\\}|\\{timestamp\\}|\\{uniqueId\\})+\\z");
}
