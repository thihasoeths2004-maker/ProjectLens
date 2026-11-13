using System.Text.RegularExpressions;

namespace ProjectLens.Services.WbsImport;

// Reads exported WBS column groups locally; the model never has to transcribe task records.
public static class WbsStructuredReader
{
    public const int MaxRows = 10_000;
    public static string ReportPhaseName(string header)
    {
        var prefix = string.Concat(header.Where(char.IsLetterOrDigit)).ToLowerInvariant().Replace("assignee", "");
        return prefix switch { "code" => "Code Development", "utcreation" => "Unit Test Case Creation",
            "utexecution" => "Unit Test Execution", _ => Regex.Replace(header, "assignee", "", RegexOptions.IgnoreCase).Trim() };
    }
    public static bool IsReportTotalColumn(string header) =>
        string.Concat(header.Where(char.IsLetterOrDigit)).ToLowerInvariant() == "codeutitallmanhour";
    public static bool IsSupportingSheet(WorkbookSheet sheet) =>
        (Regex.IsMatch(sheet.Sheet.Trim(), "^MonthlyPGMCnt_(Code|UT)$", RegexOptions.IgnoreCase) &&
            !sheet.Cells.Any(c => WbsStandardColumns.FieldForHeader(c.Text) is "plannedStart" or "plannedEnd")) ||
        (!sheet.Cells.Any(c => WbsStandardColumns.FieldForHeader(c.Text) == "name") &&
            Regex.IsMatch(sheet.Sheet.Trim(), "^(references?|lookups?|legend|definitions)$", RegexOptions.IgnoreCase));

    public static int Row(string address) => int.Parse(new string(address.SkipWhile(char.IsLetter).ToArray()));
    public static string Column(string address) => new(address.TakeWhile(char.IsLetter).ToArray());
    private static int Col(string address) => Column(address).Aggregate(0, (n, c) => n * 26 + c - 'A' + 1);

    public static bool TryRead(WorkbookSheet sheet, out List<WbsImportRow> rows, out List<string> phases)
    {
        rows = []; phases = [];
        var names = sheet.Cells.Where(c => WbsStandardColumns.FieldForHeader(c.Text) == "name").ToList();
        if (names.Count != 1) return false;
        var name = names[0];
        var groups = new List<(string Phase, int Left, int Right, int HeaderRow, List<WorkbookCell> Headers)>();
        foreach (var range in sheet.MergedRanges)
        {
            var ends = range.Replace("$", "").Split(':');
            if (ends.Length != 2 || Col(ends[0]) == Col(ends[1])) continue;
            var heading = sheet.Cells.FirstOrDefault(c => c.Address == ends[0]);
            if (string.IsNullOrWhiteSpace(heading?.Text)) continue;
            var headerRow = Row(ends[1]) + 1;
            var headers = sheet.Cells.Where(c => Row(c.Address) == headerRow && Col(c.Address) >= Col(ends[0]) && Col(c.Address) <= Col(ends[1])).ToList();
            if (!headers.Any(c => WbsStandardColumns.FieldForHeader(c.Text) == "status")) continue;
            var fields = headers.Select(c => WbsStandardColumns.FieldForHeader(c.Text)).Where(f => f is not null).ToList();
            if (fields.Count != fields.Distinct().Count()) return false;
            groups.Add((heading.Text.Trim(), Col(ends[0]), Col(ends[1]), headerRow, headers));
        }
        if (groups.Count == 0)
        {
            if (WbsPrefixedReportReader.TryRead(sheet, name, out rows, out phases)) return true;
            return TryReadFlat(sheet, name, out rows, out phases);
        }
        // A partial match must use interpretation instead of silently dropping unmatched column groups.
        if (sheet.Cells.Any(c => WbsStandardColumns.FieldForHeader(c.Text) == "status" &&
            !groups.Any(g => Row(c.Address) == g.HeaderRow && Col(c.Address) >= g.Left && Col(c.Address) <= g.Right))) return false;
        var cells = sheet.Cells.ToDictionary(c => c.Address);
        var byRow = sheet.Cells.GroupBy(c => Row(c.Address)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var group in groups)
        {
            phases.Add(group.Phase);
            foreach (var task in sheet.Cells.Where(c => Column(c.Address) == Column(name.Address) && Row(c.Address) > group.HeaderRow && !string.IsNullOrWhiteSpace(c.Text)))
            {
                if (Regex.IsMatch(task.Text.Trim(), "^(grand total|total|subtotal)$", RegexOptions.IgnoreCase)) continue;
                var number = Row(task.Address);
                if (!byRow[number].Any(c => Col(c.Address) >= group.Left && Col(c.Address) <= group.Right && !string.IsNullOrWhiteSpace(c.Text))) continue;
                var row = new WbsImportRow { Name = task.Text.Trim(), Key = sheet.Sheet + "!" + task.Address,
                    Source = sheet.Sheet + "!" + task.Address, Phase = group.Phase };
                foreach (var header in group.Headers.Where(c => !string.IsNullOrWhiteSpace(c.Text)))
                {
                    var field = WbsStandardColumns.FieldForHeader(header.Text);
                    var address = Column(header.Address) + number;
                    if (field is not null) row.StandardCells[field] = address;
                    else { row.Custom[header.Text.Trim()] = cells.TryGetValue(address, out var cell) ? cell.Date ?? cell.Text : ""; row.CustomCells[header.Text.Trim()] = address; }
                }
                row.StandardCells["name"] = task.Address;
                row.SourceSheet = sheet;
                row.SourceAddress = task.Address;
                foreach (var field in WbsStandardColumns.Fields.Keys) row.StandardCells.TryAdd(field, "");
                rows.Add(row);
                if (rows.Count > MaxRows) throw new ArgumentException($"An import supports up to {MaxRows:N0} task-phase rows. Split larger workbooks.");
            }
        }
        WbsStandardColumns.Apply(rows); // Confirmation reports any invalid source values before saving.
        return true;
    }

    private static bool TryReadFlat(WorkbookSheet sheet, WorkbookCell name, out List<WbsImportRow> rows, out List<string> phases)
    {
        rows = []; phases = [];
        var headerRow = Row(name.Address);
        var headers = sheet.Cells.Where(c => Row(c.Address) == headerRow && !string.IsNullOrWhiteSpace(c.Text)).ToList();
        var mapped = headers.Select(c => new { Cell = c, Field = WbsStandardColumns.FieldForHeader(c.Text) }).Where(c => c.Field is not null).ToList();
        if (mapped.GroupBy(h => h.Field).Any(g => g.Count() > 1)) return false;
        var phaseHeader = headers.FirstOrDefault(c => string.Concat(c.Text.Where(char.IsLetterOrDigit)).ToLowerInvariant() is "phase" or "workflowphase");
        var cells = sheet.Cells.ToDictionary(c => c.Address);
        foreach (var task in sheet.Cells.Where(c => Column(c.Address) == Column(name.Address) && Row(c.Address) > headerRow && !string.IsNullOrWhiteSpace(c.Text)))
        {
            if (Regex.IsMatch(task.Text.Trim(), "^(grand total|total|subtotal)$", RegexOptions.IgnoreCase)) continue;
            var number = Row(task.Address);
            var phase = phaseHeader is null ? sheet.Sheet : cells.GetValueOrDefault(Column(phaseHeader.Address) + number)?.Text ?? "Unresolved phase";
            var row = new WbsImportRow { Name = task.Text.Trim(), Key = sheet.Sheet + "!" + task.Address,
                Source = sheet.Sheet + "!" + task.Address, SourceSheet = sheet, SourceAddress = task.Address,
                Phase = WbsStandardColumns.NormalizePhaseName(phase), StatusSuggestedFromDates = !mapped.Any(h => h.Field == "status") };
            foreach (var field in WbsStandardColumns.Fields.Keys) row.StandardCells[field] = "";
            foreach (var header in headers)
            {
                var field = WbsStandardColumns.FieldForHeader(header.Text);
                var address = Column(header.Address) + number;
                if (field is not null) row.StandardCells[field] = address;
                else if (header != phaseHeader && !Regex.IsMatch(header.Text.Trim(), "^(no\\.?|number|#)$", RegexOptions.IgnoreCase))
                { row.Custom[header.Text.Trim()] = cells.TryGetValue(address, out var cell) ? cell.Date ?? cell.Text : ""; row.CustomCells[header.Text.Trim()] = address; }
            }
            rows.Add(row);
            if (rows.Count > MaxRows) throw new ArgumentException($"An import supports up to {MaxRows:N0} task-phase rows.");
        }
        WbsStandardColumns.Apply(rows);
        SuggestMissingStatuses(rows);
        phases = rows.Select(r => r.Phase).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return rows.Count > 0;
    }

    public static void SuggestMissingStatuses(IEnumerable<WbsImportRow> rows)
    {
        foreach (var row in rows.Where(r => r.StatusSuggestedFromDates && string.IsNullOrWhiteSpace(r.StandardCells.GetValueOrDefault("status"))))
            row.Status = row.ActualEnd.HasValue ? (byte)2 : row.ActualStart.HasValue ? (byte)1 : (byte)0;
    }
}
