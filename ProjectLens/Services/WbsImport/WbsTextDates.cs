using System.Globalization;
using System.Text.RegularExpressions;

namespace ProjectLens.Services.WbsImport;

internal enum WbsDateOrder { Unknown, MonthFirst, DayFirst, Mixed }

internal static class WbsTextDates
{
    private static readonly Regex Slash = new(@"^(?<first>\d{1,2})/(?<second>\d{1,2})/(?<year>\d{4})(?:\s+\d{1,2}:\d{2}(?::\d{2})?)?$", RegexOptions.CultureInvariant);
    internal static WbsDateOrder Infer(IEnumerable<WorkbookCell> cells)
    {
        bool month = false, day = false;
        foreach (var cell in cells.Where(c => c.Date is null))
        {
            var match = Slash.Match(cell.Text.Trim());
            if (!match.Success) continue;
            var first = int.Parse(match.Groups["first"].Value); var second = int.Parse(match.Groups["second"].Value);
            if (first is >= 1 and <= 12 && second > 12 && ParseSlash(cell.Text.Trim(), WbsDateOrder.MonthFirst, out _)) month = true;
            if (second is >= 1 and <= 12 && first > 12 && ParseSlash(cell.Text.Trim(), WbsDateOrder.DayFirst, out _)) day = true;
        }
        return month && day ? WbsDateOrder.Mixed : month ? WbsDateOrder.MonthFirst : day ? WbsDateOrder.DayFirst : WbsDateOrder.Unknown;
    }
    internal static bool TryRead(WorkbookCell? cell, WbsDateOrder order, out DateTime? value, out bool ambiguous)
    {
        value = null; ambiguous = false;
        if (cell?.Issue is not null) return false;
        if (cell?.Date is null && cell?.Number is string number)
        {
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) ||
                serial < (cell.Date1904 ? 0 : 61) || serial >= (cell.Date1904 ? 2957004 : 2958466)) return false;
            try { value = DateTime.FromOADate(serial + (cell.Date1904 ? 1462 : 0)); return true; }
            catch (ArgumentException) { return false; }
        }
        var text = (cell?.Date ?? cell?.Text ?? "").Trim();
        if (text.Length == 0) return true;
        var match = cell?.Date is null ? Slash.Match(text) : Match.Empty;
        if (match.Success)
        {
            var first = int.Parse(match.Groups["first"].Value); var second = int.Parse(match.Groups["second"].Value);
            var selected = first > 12 ? WbsDateOrder.DayFirst : second > 12 || first == second ? WbsDateOrder.MonthFirst : order;
            if (selected is WbsDateOrder.Unknown or WbsDateOrder.Mixed) { ambiguous = true; return false; }
            if (!ParseSlash(text, selected, out var date)) return false;
            value = date; return true;
        }
        var formats = new[] { "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy/M/d", "yyyy/M/d H:mm:ss", "d MMM yyyy", "d MMMM yyyy", "dd.MM.yyyy" };
        if (!DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed)) return false;
        value = parsed; return true;
    }
    private static bool ParseSlash(string text, WbsDateOrder order, out DateTime date) => DateTime.TryParseExact(text,
        order == WbsDateOrder.MonthFirst ? ["M/d/yyyy", "M/d/yyyy H:mm:ss", "M/d/yyyy H:mm"] : ["d/M/yyyy", "d/M/yyyy H:mm:ss", "d/M/yyyy H:mm"],
        CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date);
}
