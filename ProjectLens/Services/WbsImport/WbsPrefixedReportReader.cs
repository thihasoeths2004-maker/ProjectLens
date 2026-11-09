using System.Text.RegularExpressions;

namespace ProjectLens.Services.WbsImport;

internal static class WbsPrefixedReportReader
{
    private static int Col(string address) => WbsStructuredReader.Column(address).Aggregate(0, (n,c) => n * 26 + c - 'A' + 1);
    private static string Clean(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    internal static bool TryRead(WorkbookSheet sheet, WorkbookCell name, out List<WbsImportRow> rows, out List<string> phases)
    {
        rows = []; phases = [];
        var headerRow = WbsStructuredReader.Row(name.Address);
        var headers = sheet.Cells.Where(c => WbsStructuredReader.Row(c.Address) == headerRow && !string.IsNullOrWhiteSpace(c.Text)).OrderBy(c => Col(c.Address)).ToList();
        var owners = headers.Where(c => Clean(c.Text).EndsWith("assignee") && Clean(c.Text) != "assignee").ToList();
        if (owners.Count < 2) return false;
        var cells = sheet.Cells.ToDictionary(c => c.Address);
        for (var index = 0; index < owners.Count; index++)
        {
            var owner = owners[index];
            var prefix = Clean(owner.Text)[..^"assignee".Length];
            var phase = prefix switch { "code" => "Code Development", "utcreation" => "Unit Test Case Creation", "utexecution" => "Unit Test Execution", _ => Regex.Replace(owner.Text, "assignee", "", RegexOptions.IgnoreCase).Trim() };
            var block = headers.Where(h => Col(h.Address) >= Col(owner.Address) && (index + 1 == owners.Count || Col(h.Address) < Col(owners[index + 1].Address))).ToList();
            // Last block ends with its Remark, before report-wide calculation/helper columns.
            var remark = block.FirstOrDefault(h => WbsStandardColumns.FieldForHeader(h.Text) == "remark");
            if (remark is not null) block = block.Where(h => Col(h.Address) <= Col(remark.Address)).ToList();
            string? Field(WorkbookCell h)
            {
                var text = Clean(h.Text);
                if (text.StartsWith(prefix)) text = text[prefix.Length..];
                return WbsStandardColumns.FieldForHeader(text);
            }
            var mapped = block.Select(h => new { Header = h, Field = Field(h) }).Where(h => h.Field is not null).ToList();
            if (!mapped.Any(h => h.Field == "plannedStart") || !mapped.Any(h => h.Field == "plannedEnd") || mapped.GroupBy(h => h.Field).Any(g => g.Count() > 1)) { rows.Clear(); phases.Clear(); return false; }
            phases.Add(phase);
            foreach (var task in sheet.Cells.Where(c => WbsStructuredReader.Column(c.Address) == WbsStructuredReader.Column(name.Address) && WbsStructuredReader.Row(c.Address) > headerRow && !string.IsNullOrWhiteSpace(c.Text)))
            {
                if (Regex.IsMatch(task.Text.Trim(), "^(total|subtotal|grand total)$", RegexOptions.IgnoreCase)) continue;
                var rowNumber = WbsStructuredReader.Row(task.Address);
                string Address(WorkbookCell h) => WbsStructuredReader.Column(h.Address) + rowNumber;
                if (!mapped.Any(h => h.Field is "assignee" or "plannedStart" or "plannedEnd" or "actualStart" or "actualEnd" &&
                    cells.TryGetValue(Address(h.Header), out var value) && !string.IsNullOrWhiteSpace(value.Text) && value.Number != "0")) continue;
                var row = new WbsImportRow { Name = task.Text.Trim(), Key = sheet.Sheet + "!" + task.Address,
                    Source = sheet.Sheet + "!" + task.Address, Phase = phase, SourceSheet = sheet, SourceAddress = task.Address,
                    StatusSuggestedFromDates = !mapped.Any(h => h.Field == "status") };
                foreach (var field in WbsStandardColumns.Fields.Keys) row.StandardCells[field] = "";
                row.StandardCells["name"] = task.Address;
                foreach (var h in mapped) row.StandardCells[h.Field!] = Address(h.Header);
                var extra = block.Where(h => Field(h) is null).ToList();
                // Shared task columns are retained once, in the first phase.
                if (index == 0) extra.AddRange(headers.Where(h => Col(h.Address) < Col(owner.Address) && h != name && !Regex.IsMatch(h.Text.Trim(), "^(no\\.?|number|#)$", RegexOptions.IgnoreCase)));
                foreach (var header in extra)
                {
                    var address = Address(header); var cell = cells.GetValueOrDefault(address);
                    row.Custom[header.Text.Trim()] = cell?.Date ?? cell?.Text ?? "";
                    row.CustomCells[header.Text.Trim()] = address;
                }
                rows.Add(row);
                if (rows.Count > WbsStructuredReader.MaxRows) throw new ArgumentException("This report exceeds the task-phase import limit.");
            }
        }
        WbsStandardColumns.Apply(rows);
        WbsStructuredReader.SuggestMissingStatuses(rows);
        return rows.Count > 0;
    }
}
