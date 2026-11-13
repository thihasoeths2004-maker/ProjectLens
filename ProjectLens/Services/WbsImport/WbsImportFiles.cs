namespace ProjectLens.Services.WbsImport;

public static class WbsImportFiles
{
    public static List<WbsImportFile> Replace(IReadOnlyList<WbsImportFile> current, IReadOnlyList<WbsImportFile> updated)
    {
        if (updated.Count is < 1 or > 5 || updated.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != updated.Count)
            throw new ArgumentException("Select 1–5 updated workbooks with distinct file names.");
        var unknown = updated.FirstOrDefault(f => !current.Any(c => string.Equals(c.Name, f.Name, StringComparison.OrdinalIgnoreCase)));
        if (unknown is not null)
            throw new ArgumentException($"“{unknown.Name}” is not in this import. Select the updated file with its original name, or go Back to Files to change the file list.");
        return current.Select(original => updated.FirstOrDefault(f => string.Equals(f.Name, original.Name, StringComparison.OrdinalIgnoreCase)) is { } replacement
            ? new WbsImportFile { Name = original.Name, Bytes = replacement.Bytes, Description = original.Description }
            : original).ToList();
    }
}
