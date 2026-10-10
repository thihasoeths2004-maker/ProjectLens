using ProjectLens.Shared.DTOs;

namespace ProjectLens.Shared.Constants;

public static class HolidayRules
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 1000;
    public const int MaxImportRows = 5000;
    public const long MaxFileSize = 5 * 1024 * 1024;
    public static HolidayValues Normalize(HolidayValues values) => new(values.Date?.Date,
        values.Name?.Trim(), values.IsNonWorkingDay,
        string.IsNullOrWhiteSpace(values.Description) ? null : values.Description.Trim());

    public static List<string> Validate(HolidayValues values)
    {
        var errors = new List<string>();
        if (values.Date == null) errors.Add("Date is required and must be valid.");
        if (string.IsNullOrWhiteSpace(values.Name)) errors.Add("Name is required.");
        if (values.Name?.Trim().Length > MaxNameLength) errors.Add($"Name cannot exceed {MaxNameLength} characters.");
        if (values.IsNonWorkingDay == null) errors.Add("IsNonWorkingDay must be 1 or 0.");
        if (values.Description?.Trim().Length > MaxDescriptionLength) errors.Add($"Description cannot exceed {MaxDescriptionLength} characters.");
        return errors;
    }

    public static bool SameValues(HolidayEntry entry, HolidayValues values) =>
        entry.Date.Date == values.Date?.Date && entry.Name == values.Name &&
        entry.IsNonWorkingDay == values.IsNonWorkingDay && entry.Description == values.Description;

    public static HolidayImportPreview Preview(IReadOnlyList<HolidayImportRow> rows,
        IReadOnlyList<HolidayEntry> existing, bool updateExisting)
    {
        if (rows.Count == 0 || rows.Count > MaxImportRows)
            throw new InvalidOperationException($"Upload between 1 and {MaxImportRows} nonempty rows.");
        if (rows.Any(r => r.SheetRow < 2) || rows.Select(r => r.SheetRow).Distinct().Count() != rows.Count)
            throw new InvalidOperationException("The worksheet row identifiers are invalid.");
        var duplicates = rows.Where(r => r.Values.Date.HasValue).GroupBy(r => r.Values.Date!.Value.Date)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var byDate = existing.GroupBy(r => r.Date.Date).ToDictionary(g => g.Key, g => g.ToArray());
        var items = rows.Select(row =>
        {
            var values = Normalize(row.Values);
            var errors = row.Errors.Concat(Validate(values)).Distinct().ToList();
            if (values.Date is DateTime date && duplicates.Contains(date)) errors.Add("Date appears more than once in this file.");
            var matches = values.Date.HasValue ? byDate.GetValueOrDefault(values.Date.Value) : null;
            if (matches?.Length > 1) errors.Add("Multiple database records exist for this calendar date. Resolve them before importing.");
            var original = matches?.FirstOrDefault();
            var source = row with { Values = values };
            if (errors.Count > 0) return new HolidayImportItem(source, HolidayImportAction.Invalid, original, string.Join(" ", errors));
            if (original == null) return new HolidayImportItem(source, HolidayImportAction.New, null, "Validated and ready to create.");
            if (SameValues(original, values)) return new HolidayImportItem(source, HolidayImportAction.Skipped, original, "No changes; this row will be skipped.");
            return updateExisting
                ? new HolidayImportItem(source, HolidayImportAction.Update, original, "Existing date; incoming values will replace the displayed current values.")
                : new HolidayImportItem(source, HolidayImportAction.Skipped, original, "Date already exists; skip existing dates is selected.");
        }).ToArray();
        return new(updateExisting, items);
    }

    public static void EnsurePreviewUnchanged(HolidayImportPreview reviewed, HolidayImportPreview current)
    {
        if (!current.CanImport) throw new InvalidOperationException("Correct invalid rows or choose records to import before saving.");
        if (reviewed.Rows.Count != current.Rows.Count || reviewed.Rows.Zip(current.Rows).Any(pair =>
            pair.First.Action != pair.Second.Action || pair.First.Original != pair.Second.Original))
            throw new InvalidOperationException("Calendar data changed after validation. Validate the file again and review the updated preview.");
    }
}
