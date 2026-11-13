using ClosedXML.Excel;
using System.IO.Compression;
using System.Globalization;

namespace ProjectLens.Services.WbsImport;

public static class ExcelStructureInspector
{
    public static List<WorkbookSheet> Read(string fileName, byte[] bytes)
    {
        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use .xlsx workbooks. Save older .xls files as .xlsx first.");
        using var stream = new MemoryStream(bytes, writable: false);
        WorkbookFormulaCache cache;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            if (zip.Entries.Count > 2000 || zip.Entries.Sum(x => x.Length) > 40_000_000)
                throw new ArgumentException("This workbook is too large after decompression. Split it into smaller workbooks.");
            cache = WorkbookFormulaCache.Read(zip);
        }
        stream.Position = 0;
        using var book = new XLWorkbook(stream);
        var sheets = new List<WorkbookSheet>();
        var count = 0;
        foreach (var sheet in book.Worksheets)
        {
            if (sheet.Visibility != XLWorksheetVisibility.Visible) continue;
            var cells = new List<WorkbookCell>();
            foreach (var cell in sheet.CellsUsed(XLCellsUsedOptions.Contents))
            {
                if (sheet.Row(cell.Address.RowNumber).IsHidden || sheet.Column(cell.Address.ColumnNumber).IsHidden) continue;
                if (++count > 200_000) throw new ArgumentException("A workbook can contain up to 200,000 populated visible cells per import. Split larger workbooks; nothing was imported.");
                var value = cell.CachedValue;
                var address = cell.Address.ToString()!;
                var number = value.Type == XLDataType.Number ? value.GetNumber().ToString("R", CultureInfo.InvariantCulture) : null;
                string text;
                if (cell.HasFormula) text = number ?? value.ToString();
                else
                {
                    try { text = cell.GetFormattedString(CultureInfo.InvariantCulture); }
                    catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
                    { text = number ?? value.ToString(); }
                }
                var issue = value.Type == XLDataType.Error ? $"Excel error {value}. Correct this cell in Excel and save the workbook."
                    : cell.HasFormula && cache.Missing.Contains((sheet.Name, address)) ? "This formula has no saved result. Recalculate and save the workbook in Excel before importing." : null;
                if (text.Length > 2000) throw new ArgumentException($"Cell {sheet.Name}!{cell.Address} contains too much text.");
                string? date = value.Type == XLDataType.DateTime ? value.GetDateTime().ToString(value.GetDateTime().TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : null;
                cells.Add(new(address, text, date, cell.HasFormula ? cell.FormulaA1 : "",
                    cell.Style.Fill.BackgroundColor.ToString(), cell.Style.Alignment.Indent, number, cache.Date1904, issue));
            }
            if (cells.Count > 0)
            {
                var extracted = new WorkbookSheet(fileName, sheet.Name,
                sheet.MergedRanges.Select(x => x.RangeAddress.ToString()!).ToList(), cells,
                HasHiddenColumns: sheet.ColumnsUsed().Any(column => column.IsHidden));
                var taskHeading = cells.FirstOrDefault(c => WbsStandardColumns.FieldForHeader(c.Text) == "name");
                if (taskHeading is not null)
                {
                    var headers = sheet.CellsUsed(XLCellsUsedOptions.Contents)
                        .Where(c => c.Address.RowNumber == WbsStructuredReader.Row(taskHeading.Address))
                        .Select(c => new { Column = c.Address.ColumnNumber, Hidden = sheet.Column(c.Address.ColumnNumber).IsHidden,
                            Name = c.CachedValue.ToString().Replace('\n', ' ').Trim() }).Where(c => c.Name.Length > 0).OrderBy(c => c.Column).ToList();
                    var owners = headers.Where(c => string.Concat(c.Name.Where(char.IsLetterOrDigit)).EndsWith("Assignee", StringComparison.OrdinalIgnoreCase)).ToList();
                    var hiddenHeaders = headers.Where(c => c.Hidden).Select(c => c.Name).ToList();
                    foreach (var header in headers.Where(c => c.Hidden))
                    {
                        var owner = owners.LastOrDefault(c => c.Column <= header.Column);
                        extracted.Exclusions.Add(new(fileName, sheet.Name, owner is null ? "Report" : "Column",
                            owner is null ? null : WbsStructuredReader.ReportPhaseName(owner.Name), header.Name,
                            "Hidden in Excel; not imported. Unhide this column to include its values."));
                    }
                    if (hiddenHeaders.Count > 0)
                        extracted.SkippedItems.Add($"{sheet.Name}: excluded hidden columns: {string.Join(", ", hiddenHeaders)}.");
                }
                sheets.Add(extracted);
            }
        }
        if (sheets.Count == 0) throw new ArgumentException("No visible worksheet data was found.");
        return sheets;
    }
}
