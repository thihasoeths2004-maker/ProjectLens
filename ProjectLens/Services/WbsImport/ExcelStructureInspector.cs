using ClosedXML.Excel;
using System.IO.Compression;

namespace ProjectLens.Services.WbsImport;

public static class ExcelStructureInspector
{
    public static List<WorkbookSheet> Read(string fileName, byte[] bytes)
    {
        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use .xlsx workbooks. Save older .xls files as .xlsx first.");
        using var stream = new MemoryStream(bytes, writable: false);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            if (zip.Entries.Count > 2000 || zip.Entries.Sum(x => x.Length) > 40_000_000)
                throw new ArgumentException("This workbook is too large after decompression. Split it into smaller workbooks.");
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
                var text = cell.HasFormula ? cell.CachedValue.ToString() : cell.GetFormattedString();
                if (text.Length > 2000) throw new ArgumentException($"Cell {sheet.Name}!{cell.Address} contains too much text.");
                string? date = !cell.HasFormula && cell.DataType == XLDataType.DateTime && cell.TryGetValue<DateTime>(out var value)
                    ? value.ToString("yyyy-MM-dd") : null;
                cells.Add(new(cell.Address.ToString(), text, date, cell.HasFormula ? cell.FormulaA1 : "",
                    cell.Style.Fill.BackgroundColor.ToString(), cell.Style.Alignment.Indent));
            }
            if (cells.Count > 0) sheets.Add(new(fileName, sheet.Name,
                sheet.MergedRanges.Select(x => x.RangeAddress.ToString()).ToList(), cells));
        }
        if (sheets.Count == 0) throw new ArgumentException("No visible worksheet data was found.");
        return sheets;
    }
}
