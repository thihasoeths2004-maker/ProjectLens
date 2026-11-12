using System.Globalization;

namespace ProjectLens.Services.WbsImport;

public static class WbsImportHours
{
    private const string WarningPrefix = "Hour precision:";
    public static void Normalize(WbsImportDraft draft)
    {
        foreach (var row in draft.Rows)
        {
            var changes = new List<string>();
            row.Hours = Round("Planned", row.Hours, changes);
            row.ActualHours = Round("Actual", row.ActualHours, changes);
            if (changes.Count > 0) row.HourRoundingNote = string.Join(" · ", changes);
        }
        var changedRows = draft.Rows.Count(r => !string.IsNullOrWhiteSpace(r.HourRoundingNote));
        draft.Warnings.RemoveAll(w => w.StartsWith(WarningPrefix, StringComparison.Ordinal));
        if (changedRows > 0) draft.Warnings.Add($"{WarningPrefix} planned/actual hours in {changedRows} task-phase rows were rounded to two decimal places (half up). Original and rounded values are shown beside the hours in the preview. Custom numeric fields retain their precision.");
    }

    private static decimal? Round(string label, decimal? value, List<string> changes)
    {
        // Do not make invalid negatives or out-of-range input look valid by rounding.
        if (value is null or < 0 or > 9999999999999999.99m) return value;
        var rounded = decimal.Round(value.Value, 2, MidpointRounding.AwayFromZero);
        if (rounded != value.Value) changes.Add($"{label}: {value.Value.ToString(CultureInfo.InvariantCulture)} → {rounded.ToString("0.00", CultureInfo.InvariantCulture)} hours");
        return rounded;
    }
}
