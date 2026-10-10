using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using ClosedXML.Excel;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Services;

public static class HolidayExcel
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly string[] Headers = ["Date", "Name", "IsNonWorkingDay", "Description"];
    private static readonly XNamespace SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static byte[] Export(IReadOnlyList<HolidayEntry> entries)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Holidays");
        for (var column = 0; column < Headers.Length; column++) sheet.Cell(1, column + 1).Value = Headers[column];
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var row = index + 2;
            sheet.Cell(row, 1).Value = entry.Date.Date;
            sheet.Cell(row, 2).Value = entry.Name;
            sheet.Cell(row, 3).Value = entry.IsNonWorkingDay ? 1 : 0;
            sheet.Cell(row, 4).Value = entry.Description ?? "";
        }
        Style(sheet, Headers.Length);
        sheet.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";
        sheet.Column(4).Style.Alignment.WrapText = true;
        sheet.Range(1, 1, entries.Count + 1, Headers.Length).SetAutoFilter();
        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }

    public static byte[] Template()
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Holidays");
        for (var i = 0; i < Headers.Length; i++) sheet.Cell(1, i + 1).Value = Headers[i];
        sheet.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";
        sheet.Range(2, 3, HolidayRules.MaxImportRows + 1, 3).CreateDataValidation().List("\"1,0\"", true);
        Style(sheet, 4);
        var instructions = book.AddWorksheet("Instructions");
        string[] guidance = ["Holiday import instructions",
            "Fill the Holidays sheet only. Instructions and Example are not imported.",
            "Keep the four headers in their original order. Do not include Id.",
            "Date: Excel date or text yyyy-mm-dd. One record per calendar date; no formulas.",
            "Name: required, up to 200 characters. Unicode names are supported.",
            "IsNonWorkingDay: required 1 or 0. Only 1 excludes a weekday; weekends remain excluded.",
            "Description: optional, up to 1000 characters.",
            "Maximum 5000 nonempty rows and 5 MB. Save as .xlsx.",
            "Existing dates are skipped by default. Select Update existing dates to replace their values.",
            "Any invalid row blocks the entire import. Review the preview before importing.",
            "Each date is specific to its year. Import never deletes dates absent from the workbook."];
        for (var i = 0; i < guidance.Length; i++) instructions.Cell(i + 1, 1).Value = guidance[i];
        instructions.Column(1).Width = 100;
        instructions.Column(1).Style.Alignment.WrapText = true;
        instructions.Cell(1, 1).Style.Font.Bold = true;
        var example = book.AddWorksheet("Example");
        for (var i = 0; i < Headers.Length; i++) example.Cell(1, i + 1).Value = Headers[i];
        example.Cell(2, 1).Value = new DateTime(2026, 1, 1);
        example.Cell(2, 1).Style.DateFormat.Format = "yyyy-mm-dd";
        example.Cell(2, 2).Value = "New Year Holiday";
        example.Cell(2, 3).Value = 1;
        example.Cell(2, 4).Value = "Myanmar public holiday";
        Style(example, 4);
        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }

    public static byte[] ErrorReport(HolidayImportPreview preview)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Validation errors");
        string[] headers = ["Sheet row", .. Headers, "Errors"];
        for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        var index = 2;
        foreach (var item in preview.Rows.Where(r => r.Action == HolidayImportAction.Invalid))
        {
            sheet.Cell(index, 1).Value = item.Source.SheetRow;
            // Assign text values, never formulas, including user-entered strings beginning with '='.
            sheet.Cell(index, 2).Value = item.Source.DateText;
            sheet.Cell(index, 3).Value = item.Source.Values.Name ?? "";
            sheet.Cell(index, 4).Value = item.Source.Values.IsNonWorkingDay is bool flag ? (flag ? "1" : "0") : "Invalid / blank";
            sheet.Cell(index, 5).Value = item.Source.Values.Description ?? "";
            sheet.Cell(index++, 6).Value = item.Message;
        }
        Style(sheet, 6);
        sheet.Column(6).Width = 75;
        sheet.Column(6).Style.Alignment.WrapText = true;
        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }

    private static void Style(IXLWorksheet sheet, int columns)
    {
        var header = sheet.Range(1, 1, 1, columns);
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#203350");
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Font.Bold = true;
        sheet.Row(1).Height = 26;
        sheet.SheetView.FreezeRows(1);
        sheet.Column(1).Width = 18;
        sheet.Column(2).Width = 32;
        sheet.Column(3).Width = 23;
        sheet.Column(4).Width = 55;
    }

    public static IReadOnlyList<HolidayImportRow> Read(Stream input)
    {
        if (!input.CanSeek || input.Length == 0 || input.Length > HolidayRules.MaxFileSize)
            throw new InvalidDataException("Choose a nonempty .xlsx file no larger than 5 MB.");
        input.Position = 0;
        try
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read, true);
            if (zip.Entries.Count > 500 || zip.Entries.Sum(e => e.Length) > 50 * 1024 * 1024L ||
                zip.Entries.Any(e => e.Length > 20 * 1024 * 1024L))
                throw new InvalidDataException("The workbook expands beyond the supported processing limits.");
            if (zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
                throw new InvalidDataException("The workbook contains duplicate package parts.");
            if (zip.Entries.Any(e => e.FullName.Contains("vba", StringComparison.OrdinalIgnoreCase) ||
                e.FullName.Contains("externalLinks", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Macros and external links are not supported.");
            var contentTypes = Load(zip, "[Content_Types].xml");
            if (!contentTypes.Descendants().Any(e => (string?)e.Attribute("ContentType") ==
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"))
                throw new InvalidDataException("Only standard .xlsx workbooks are supported.");
            foreach (var part in zip.Entries.Where(e => e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
                if (Load(zip, part.FullName).Descendants().Any(e => (string?)e.Attribute("TargetMode") == "External"))
                    throw new InvalidDataException("External workbook links are not supported.");
            var workbook = Load(zip, "xl/workbook.xml");
            var sheet = workbook.Descendants(SheetNs + "sheet").SingleOrDefault(s => (string?)s.Attribute("name") == "Holidays")
                ?? throw new InvalidDataException("The workbook must contain a sheet named Holidays.");
            var relationships = Load(zip, "xl/_rels/workbook.xml.rels");
            var relationship = relationships.Root!.Elements().SingleOrDefault(e =>
                (string?)e.Attribute("Id") == (string?)sheet.Attribute(RelNs + "id"))
                ?? throw new InvalidDataException("The Holidays worksheet relationship is missing.");
            var target = (string?)relationship.Attribute("Target") ?? "";
            var sheetPath = new Uri(new Uri("https://package.invalid/xl/workbook.xml"), target).AbsolutePath.TrimStart('/');
            if (!sheetPath.StartsWith("xl/worksheets/", StringComparison.Ordinal))
                throw new InvalidDataException("The Holidays worksheet path is unsupported.");
            var strings = zip.GetEntry("xl/sharedStrings.xml") == null ? [] :
                Load(zip, "xl/sharedStrings.xml").Descendants(SheetNs + "si")
                    .Select(s => string.Concat(s.Descendants(SheetNs + "t").Select(t => t.Value))).ToArray();
            if (strings.Length > 50000) throw new InvalidDataException("The workbook contains too many shared strings.");
            var date1904 = (string?)workbook.Root?.Element(SheetNs + "workbookPr")?.Attribute("date1904") is "1" or "true";
            var data = Load(zip, sheetPath).Root?.Element(SheetNs + "sheetData")
                ?? throw new InvalidDataException("The Holidays worksheet is missing its data.");
            var rows = new List<HolidayImportRow>();
            var headerFound = false;
            var visited = 0;
            var previousRow = 0;
            foreach (var row in data.Elements(SheetNs + "row"))
            {
                if (++visited > 20000) throw new InvalidDataException("The workbook contains too many worksheet rows, including empty rows.");
                if (!int.TryParse((string?)row.Attribute("r"), out var rowNumber) || rowNumber <= previousRow || rowNumber > 1048576)
                    throw new InvalidDataException("Worksheet row numbers are invalid.");
                previousRow = rowNumber;
                var cells = new Dictionary<int, XElement>();
                foreach (var cell in row.Elements(SheetNs + "c"))
                {
                    var reference = (string?)cell.Attribute("r") ?? "";
                    var letters = new string(reference.TakeWhile(c => c is >= 'A' and <= 'Z').ToArray());
                    var column = letters.Aggregate(0, (value, ch) => checked(value * 26 + ch - 'A' + 1));
                    if (column < 1 || column > 16384 || reference[letters.Length..] != rowNumber.ToString(CultureInfo.InvariantCulture) || !cells.TryAdd(column, cell))
                        throw new InvalidDataException("Worksheet cell references are invalid.");
                    if (cells.Count > 256) throw new InvalidDataException("Too many columns in the Holidays sheet.");
                }
                string Text(int column) => cells.TryGetValue(column, out var cell) ? CellText(cell, strings) : "";
                if (cells.Any(c => c.Key > 4 && (CellText(c.Value, strings).Length > 0 || c.Value.Element(SheetNs + "f") != null)))
                    throw new InvalidDataException($"Row {rowNumber} contains unsupported extra columns.");
                if (rowNumber == 1)
                {
                    if (!Enumerable.Range(1, 4).Select(Text).SequenceEqual(Headers) || cells.Values.Any(c => c.Element(SheetNs + "f") != null))
                        throw new InvalidDataException("Row 1 must contain exactly: Date, Name, IsNonWorkingDay, Description (in that order).");
                    headerFound = true;
                    continue;
                }
                var values = Enumerable.Range(1, 4).Select(Text).ToArray();
                if (values.All(string.IsNullOrWhiteSpace) && cells.Values.All(c => c.Element(SheetNs + "f") == null)) continue;
                if (rows.Count == HolidayRules.MaxImportRows) throw new InvalidDataException("The Holidays sheet exceeds 5000 nonempty rows.");
                var errors = new List<string>();
                foreach (var cell in cells.Where(c => c.Key <= 4))
                {
                    if (cell.Value.Element(SheetNs + "f") != null) errors.Add($"{Headers[cell.Key - 1]}: formulas are not allowed.");
                    if ((string?)cell.Value.Attribute("t") == "e") errors.Add($"{Headers[cell.Key - 1]}: Excel error cells are not allowed.");
                }
                var date = ReadDate(cells.GetValueOrDefault(1), values[0].Trim(), date1904);
                if (date == null) errors.Add("Date must be a valid Excel date or yyyy-mm-dd text.");
                var flagType = (string?)cells.GetValueOrDefault(3)?.Attribute("t");
                bool? flag = null;
                if (flagType is null or "n")
                {
                    if (decimal.TryParse(values[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is 0 or 1) flag = number == 1;
                }
                else if (flagType is "s" or "inlineStr" or "str")
                    flag = values[2].Trim() switch { "1" => true, "0" => false, _ => null };
                rows.Add(new(rowNumber, values[0], new(date, values[1], flag, values[3]), errors));
            }
            if (!headerFound) throw new InvalidDataException("The Holidays sheet is missing its header row.");
            if (rows.Count == 0) throw new InvalidDataException("The Holidays sheet has no records. Add holidays below its header row.");
            return rows;
        }
        catch (Exception ex) when (ex is not InvalidDataException && ex is XmlException or IOException or OverflowException or ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("The file is corrupt or is not a supported .xlsx workbook.", ex); }
    }

    private static XDocument Load(ZipArchive zip, string name)
    {
        var part = zip.GetEntry(name) ?? throw new InvalidDataException($"The workbook is missing {name}.");
        using var stream = part.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20 * 1024 * 1024 });
        return XDocument.Load(reader);
    }

    private static string CellText(XElement cell, string[] strings)
    {
        var type = (string?)cell.Attribute("t");
        var value = cell.Element(SheetNs + "v")?.Value ?? "";
        if (type == "inlineStr") return string.Concat(cell.Element(SheetNs + "is")?.Descendants(SheetNs + "t").Select(t => t.Value) ?? []);
        if (type != "s") return value;
        if (!int.TryParse(value, out var index) || index < 0 || index >= strings.Length)
            throw new InvalidDataException("A workbook shared-string reference is invalid.");
        return strings[index];
    }

    private static DateTime? ReadDate(XElement? cell, string text, bool date1904)
    {
        if (cell == null || cell.Element(SheetNs + "f") != null) return null;
        var type = (string?)cell.Attribute("t");
        if (type is "s" or "inlineStr" or "str")
            return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.Date : null;
        if (type == "d")
        {
            try { return XmlConvert.ToDateTime(text, XmlDateTimeSerializationMode.RoundtripKind).Date; }
            catch (FormatException) { return null; }
        }
        if (type is not null and not "n" || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) ||
            !double.IsFinite(serial) || serial < 0 || serial > 2958465) return null;
        var days = Math.Floor(serial);
        if (!date1904 && days == 60) return null; // Excel's fictitious 1900-02-29.
        try { return (date1904 ? new DateTime(1904, 1, 1) : days < 60 ? new DateTime(1899, 12, 31) : new DateTime(1899, 12, 30)).AddDays(days); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
