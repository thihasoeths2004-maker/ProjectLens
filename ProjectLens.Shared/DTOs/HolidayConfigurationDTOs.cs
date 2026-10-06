namespace ProjectLens.Shared.DTOs;

public sealed record HolidayEntry(int Id, DateTime Date, string Name, bool IsNonWorkingDay, string? Description);
public sealed record HolidayValues(DateTime? Date, string? Name, bool? IsNonWorkingDay, string? Description);
public sealed record HolidayImportRow(int SheetRow, string DateText, HolidayValues Values, IReadOnlyList<string> Errors);
public enum HolidayImportAction { New, Update, Skipped, Invalid }
public sealed record HolidayImportItem(HolidayImportRow Source, HolidayImportAction Action,
    HolidayEntry? Original, string Message);
public sealed record HolidayImportPreview(bool UpdateExisting, IReadOnlyList<HolidayImportItem> Rows)
{
    public int Created => Rows.Count(r => r.Action == HolidayImportAction.New);
    public int Updated => Rows.Count(r => r.Action == HolidayImportAction.Update);
    public int Skipped => Rows.Count(r => r.Action == HolidayImportAction.Skipped);
    public int Invalid => Rows.Count(r => r.Action == HolidayImportAction.Invalid);
    public bool CanImport => Invalid == 0 && Created + Updated > 0;
}
public sealed record HolidayImportResult(int Created, int Updated, int Skipped);
