using System.Globalization;
using System.Text.RegularExpressions;

namespace ProjectLens.Services.WbsImport;

public static class WbsStandardColumns
{
    public static readonly IReadOnlyDictionary<string, string> Fields = new Dictionary<string, string>
    {
        ["name"] = "Task name", ["status"] = "Status", ["assignee"] = "Assignee", ["reviewer"] = "Reviewer",
        ["plannedStart"] = "Planned start", ["plannedEnd"] = "Planned end", ["actualStart"] = "Actual start",
        ["actualEnd"] = "Actual end", ["hours"] = "Planned man-hours", ["actualHours"] = "Actual man-hours", ["remark"] = "Remark"
    };
    private static readonly Dictionary<string, string[]> Headers = new()
    {
        ["name"] = ["taskname"], ["status"] = ["status", "taskstatus"], ["assignee"] = ["assignee"],
        ["reviewer"] = ["reviewer", "internalreviewer"], ["plannedStart"] = ["startplan", "plannedstart", "planstart"],
        ["plannedEnd"] = ["endplan", "plannedend", "planend"], ["actualStart"] = ["startactual", "actualstart"],
        ["actualEnd"] = ["endactual", "actualend"], ["hours"] = ["manhourplan", "plannedhours", "plannedmanhours", "planmanhour"],
        ["actualHours"] = ["manhouractual", "actualhours", "actualmanhours", "actualmanhour"], ["remark"] = ["remark", "remarks"]
    };
    private static string Normalize(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    public static string? FieldForHeader(string text) => Headers.FirstOrDefault(x => x.Value.Contains(Normalize(text))).Key;

    public static List<ImportStandardLayout> Layouts(IEnumerable<WbsImportRow> rows) => rows
        .GroupBy(r => (r.SourceSheet, r.Phase, Signature: string.Join("|", Fields.Keys.Select(f => Column(r.StandardCells.GetValueOrDefault(f) ?? "")))))
        .Select(g => new ImportStandardLayout(g.First(), g.ToList())).ToList();

    public static void ApplyLayouts(IEnumerable<ImportStandardLayout> layouts)
    {
        foreach (var layout in layouts)
        foreach (var row in layout.Rows)
        foreach (var field in Fields.Keys)
        {
            var source = layout.Sample.StandardCells.GetValueOrDefault(field) ?? "";
            row.StandardCells[field] = string.IsNullOrWhiteSpace(source) ? "" : Column(source) + Number(row.SourceAddress);
        }
    }
    private static string Column(string address) => new(address.TakeWhile(char.IsLetter).ToArray());
    private static int Number(string address) => int.TryParse(new string(address.SkipWhile(char.IsLetter).ToArray()), out var n) ? n : 0;
    private static int ColumnNumber(string address) => Column(address).Aggregate(0, (n, c) => n * 26 + c - 'A' + 1);

    private static string? DetectAddress(WbsImportRow row, WorkbookSheet sheet, string address, string[] headers, bool shared = false)
    {
        var candidates = sheet.Cells.Where(c => Number(c.Address) < Number(address) && headers.Contains(Normalize(c.Text))).ToList();
        if (!shared)
        {
            var spans = sheet.MergedRanges.Select(range => range.Replace("$", "").Split(':'))
                .Where(parts => parts.Length == 2 && sheet.Cells.Any(c => c.Address == parts[0] && c.Text.Trim() == row.Phase)).ToList();
            if (spans.Count == 1)
                candidates = candidates.Where(c => ColumnNumber(c.Address) >= ColumnNumber(spans[0][0]) && ColumnNumber(c.Address) <= ColumnNumber(spans[0][1])).ToList();
        }
        var nearest = candidates.GroupBy(c => Number(c.Address)).OrderByDescending(g => g.Key).FirstOrDefault()?.ToList();
        return nearest?.Count == 1 ? Column(nearest[0].Address) + Number(address) : null;
    }

    public static string ColumnLabel(WbsImportRow row, string address)
    {
        var knownHeaders = Headers.Values.SelectMany(x => x).Concat(row.Custom.Keys.Select(Normalize)).ToHashSet();
        var headerRows = row.SourceSheet?.Cells.Where(c => knownHeaders.Contains(Normalize(c.Text)))
            .Select(c => Number(c.Address)).ToHashSet() ?? [];
        var header = row.SourceSheet?.Cells.Where(c => Column(c.Address) == Column(address) && Number(c.Address) < Number(row.SourceAddress) && headerRows.Contains(Number(c.Address)))
            .OrderByDescending(c => Number(c.Address)).FirstOrDefault();
        return string.IsNullOrWhiteSpace(header?.Text) ? "Unnamed Excel column" : header.Text;
    }

    public static IEnumerable<ImportChoiceText> ColumnChoices(WbsImportRow row)
    {
        var addresses = (row.SourceSheet?.Cells.Where(c => Number(c.Address) == Number(row.SourceAddress)).Select(c => c.Address) ?? [])
            .Concat(row.StandardCells.Values.Where(x => !string.IsNullOrWhiteSpace(x))).Distinct();
        return addresses.Select(address => new ImportChoiceText(address, ColumnLabel(row, address) + " — " +
            (row.SourceSheet?.Cells.FirstOrDefault(c => c.Address == address) is { } cell ? cell.Date ?? cell.Text : "(blank)")));
    }

    public static string InferCustomType(IEnumerable<string> values)
    {
        var populated = values.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList();
        if (populated.Count > 0 && populated.All(x => bool.TryParse(x, out _))) return "Boolean";
        if (populated.Count > 0 && populated.All(x => DateTime.TryParseExact(x, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _))) return "Date";
        // Preserve identifiers such as 00123 and mixed columns as text. Users can override the suggestion.
        return populated.Count > 0 && populated.All(x => !Regex.IsMatch(x, "^[+-]?0[0-9]+")
            && decimal.TryParse(x, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) ? "Number" : "Text";
    }

    public static bool IsValidCustomValue(string type, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return ProjectLens.Shared.Constants.CustomFieldTypes.IsSupported(type);
        if (type == "Date") return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        return ProjectLens.Shared.Constants.CustomFieldTypes.TryParse(type, value, out _);
    }

    public static void Prepare(WbsImportRow row, WorkbookSheet sheet, string address)
    {
        row.SourceSheet = sheet; row.SourceAddress = address;
        var suggested = row.StandardCells ?? [];
        row.StandardCells = new(StringComparer.Ordinal);
        foreach (var field in Fields.Keys)
        {
            // Prefer exact, unambiguous workbook headers over AI-transcribed values.
            var detected = DetectAddress(row, sheet, address, Headers[field], field == "name");
            var ai = suggested.GetValueOrDefault(field)?.Replace("$", "").Trim().ToUpperInvariant() ?? "";
            row.StandardCells[field] = detected ?? (sheet.Cells.Any(c => c.Address == ai) ? ai : "");
        }
        foreach (var key in row.Custom.Keys.ToList())
        {
            var source = DetectAddress(row, sheet, address, [Normalize(key)]);
            if (source is not null)
            {
                var cell = sheet.Cells.FirstOrDefault(c => c.Address == source);
                row.Custom[key] = cell?.Date ?? cell?.Text ?? "";
            }
        }
    }

    public static string SourceValue(WbsImportRow row, string field)
    {
        var address = row.StandardCells.GetValueOrDefault(field)?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(address)) return "Keep interpreted value: " + CurrentValue(row, field);
        var cell = row.SourceSheet?.Cells.FirstOrDefault(c => c.Address == address);
        return cell is null ? "(blank cell)" : (cell.Date ?? cell.Text);
    }

    public static string CurrentValue(WbsImportRow row, string field) => field switch
    {
        "name" => row.Name, "status" => row.Status switch { 0 => "Not started", 1 => "In progress", 2 => "Completed", 3 => "On hold", 4 => "Cancelled", _ => "Unknown" },
        "assignee" => row.Assignee, "reviewer" => row.Reviewer, "remark" => row.Remark,
        "plannedStart" => row.PlannedStart?.ToString("yyyy-MM-dd") ?? "(empty)", "plannedEnd" => row.PlannedEnd?.ToString("yyyy-MM-dd") ?? "(empty)",
        "actualStart" => row.ActualStart?.ToString("yyyy-MM-dd") ?? "(empty)", "actualEnd" => row.ActualEnd?.ToString("yyyy-MM-dd") ?? "(empty)",
        "hours" => row.Hours?.ToString(CultureInfo.InvariantCulture) ?? "(empty)", "actualHours" => row.ActualHours?.ToString(CultureInfo.InvariantCulture) ?? "(empty)", _ => ""
    };

    public static List<string> Apply(IEnumerable<WbsImportRow> rows)
    {
        var errors = new List<string>();
        var allRows = rows.ToList();
        var sheets = allRows.Where(r => r.SourceSheet is not null).Select(r => r.SourceSheet!).Distinct()
            .ToDictionary(s => s, s => s.Cells.ToDictionary(c => c.Address));
        foreach (var row in allRows)
        foreach (var field in Fields.Keys)
        {
            var address = row.StandardCells.GetValueOrDefault(field)?.Trim().ToUpperInvariant() ?? "";
            if (address.Length == 0) continue;
            if (!Regex.IsMatch(address, "^[A-Z]{1,3}[1-9][0-9]{0,6}$") || Number(address) > 1048576 || ColumnNumber(address) > 16384 || row.SourceSheet is null)
            { errors.Add($"{row.Source}: {Fields[field]} needs a valid cell address from this sheet."); continue; }
            row.StandardCells[field] = address;
            sheets[row.SourceSheet].TryGetValue(address, out var cell);
            var text = cell?.Text.Trim() ?? "";
            if (field is "plannedStart" or "plannedEnd" or "actualStart" or "actualEnd")
            {
                DateTime? date = null;
                // Typed Excel dates carry ISO metadata. Text dates must contain a four-digit year.
                var raw = cell?.Date ?? text;
                if (raw.Length > 0)
                {
                    var formats = new[] { "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy/M/d", "yyyy/M/d H:mm:ss", "d MMM yyyy", "d MMMM yyyy", "M/d/yyyy", "M/d/yyyy H:mm:ss", "dd/MM/yyyy", "dd.MM.yyyy" };
                    if (!DateTime.TryParseExact(raw, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed))
                    { errors.Add($"{row.Source}: {Fields[field]} at {address} is not an unambiguous date. Use a typed Excel date or edit the date in the preview."); continue; }
                    // Numeric text dates such as 03/04/2026 are intentionally rejected when both interpretations fit.
                    if (cell?.Date is null && Regex.IsMatch(text, "^[0-9]{1,2}/[0-9]{1,2}/[0-9]{4}$"))
                    {
                        var parts = text.Split('/');
                        if (int.Parse(parts[0]) <= 12 && int.Parse(parts[1]) <= 12 && parts[0] != parts[1])
                        { errors.Add($"{row.Source}: {address} has an ambiguous text date. Convert it to an Excel date or leave its mapping empty and correct it in the preview."); continue; }
                    }
                    date = parsed;
                }
                switch (field) { case "plannedStart": row.PlannedStart = date; break; case "plannedEnd": row.PlannedEnd = date; break; case "actualStart": row.ActualStart = date; break; case "actualEnd": row.ActualEnd = date; break; }
            }
            else if (field is "hours" or "actualHours")
            {
                decimal? hours = null;
                if (text.Length > 0)
                {
                    if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                    { errors.Add($"{row.Source}: {Fields[field]} at {address} must be a number of hours."); continue; }
                    hours = parsed;
                }
                if (field == "hours") row.Hours = hours; else row.ActualHours = hours;
            }
            else switch (field)
            {
                case "name": row.Name = text; break;
                case "assignee": row.Assignee = string.IsNullOrWhiteSpace(text) ? "(Unassigned in workbook)" : text; break;
                case "reviewer": row.Reviewer = text; break;
                case "remark": row.Remark = text; break;
                case "status":
                    var status = Normalize(text) switch { "notstarted" or "0" => 0, "inprogress" or "1" => 1, "completed" or "complete" or "2" => 2, "onhold" or "3" => 3, "cancelled" or "canceled" or "4" => 4, _ => -1 };
                    if (status < 0) errors.Add($"{row.Source}: status at {address} is unknown. Leave its mapping empty and select the status in the preview.");
                    else row.Status = (byte)status;
                    break;
            }
        }
        return errors;
    }
}

public sealed record ImportChoiceText(string Address, string Label);
