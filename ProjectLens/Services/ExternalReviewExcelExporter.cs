using System.Globalization;
using ClosedXML.Excel;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Services;

// The template owns presentation; this exporter only supplies the authorized snapshot.
public static class ExternalReviewExcelExporter
{
    public const string ResourceName = "ProjectLens.Resources.Excel.ExternalReviewDefault.xlsx";
    public const string DataTableName = "ReviewData";
    private const string PrimaryCategoryColumn = "Review category — Primary";
    public static readonly IReadOnlyList<string> Columns = Array.AsReadOnly(new[]
    {
        "Team", "Project", "Review No", "Review date", "Standard review phase", "Project phase",
        "Task / program", "Responsible member", PrimaryCategoryColumn, "Review category — Secondary",
        "Review", "Remark", "Review ID", "Review count", "Review month", "Review week start", "Task detail ID"
    });
    public static readonly IReadOnlyList<string> Sheets = Array.AsReadOnly(new[]
    {
        "Report information", "Reviews", "Standard review phase pivot", "Category pivot", "Weekly analysis", "Field guide"
    });

    public static MemoryStream CreateWorkbook(ExternalReviewExportData data, CancellationToken cancellationToken = default)
    {
        using var template = typeof(ExternalReviewExcelExporter).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The Excel report template is unavailable. Please contact your administrator.");
        return CreateWorkbook(template, data, cancellationToken);
    }

    public static MemoryStream CreateWorkbook(Stream template, ExternalReviewExportData data, CancellationToken cancellationToken = default)
    {
        if (data.Rows.Count == 0) throw new InvalidOperationException("No reviews match the current filters.");
        if (data.Rows.Count > ExternalReviewExportData.MaximumRows)
            throw new InvalidOperationException("Too many reviews for one Excel worksheet. Narrow the filters and export again.");
        cancellationToken.ThrowIfCancellationRequested();
        using var book = new XLWorkbook(template);
        ValidateTemplate(book);
        var sheet = book.Worksheet("Reviews");
        var table = sheet.Table(DataTableName);
        var lastRow = data.Rows.Count + 4;
        // Capture each insertion-cell format before resizing. No hard-coded redesign of the workbook.
        var styles = Enumerable.Range(1, Columns.Count).Select(c => sheet.Cell(5, c).Style).ToArray();
        var rowHeight = sheet.Row(5).Height;
        table.DataRange.Clear(XLClearOptions.Contents);
        table.Resize(sheet.Range(4, 1, lastRow, Columns.Count));
        sheet.Cell(5, 1).InsertData(data.Rows.Select(row => Values(row, cancellationToken)));
        for (var column = 1; column <= Columns.Count; column++)
            sheet.Range(5, column, lastRow, column).Style = styles[column - 1];
        sheet.Rows(5, lastRow).Height = rowHeight;
        // Text type preserves leading zeroes and treats user text beginning with '=' as literal text.
        sheet.Range(5, 3, lastRow, 3).Style.NumberFormat.Format = "@";
        sheet.Columns("M:Q").Hide();
        sheet.PageSetup.PrintAreas.Clear();
        sheet.PageSetup.PrintAreas.Add($"A1:L{lastRow}");

        var info = book.Worksheet("Report information");
        info.Cell("C5").Value = data.ProjectScope;
        info.Cell("C6").Value = string.Create(CultureInfo.InvariantCulture, $"{data.Filter.Start:dd MMM yyyy} – {data.Filter.End:dd MMM yyyy}");
        info.Cell("C7").Value = data.AppliedFilters;
        info.Cell("C8").Value = data.PreparedAt.ToOffset(TimeSpan.FromMinutes(390)).DateTime;
        info.Cell("C8").Style.NumberFormat.Format = "dd mmm yyyy hh:mm \"MMT\"";
        info.Cell("C9").Value = data.Rows.Count;
        // Long search/filter descriptions remain readable without changing the sheet structure.
        info.Row(7).Height = Math.Max(info.Row(7).Height, 15 * Math.Ceiling(data.AppliedFilters.Length / 75d));
        foreach (var cache in book.PivotCaches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            cache.Refresh();
            cache.SetItemsToRetainPerField(XLItemsToRetain.None).SetRefreshDataOnOpen(true).SetSaveSourceData(true);
        }
        book.Properties.Title = "External Review";
        book.Properties.Subject = "Filtered reviews and analysis";
        book.Properties.Author = "ProjectLens";
        book.Properties.Comments = "One row per review. All analyses use the exported ReviewData table.";
        cancellationToken.ThrowIfCancellationRequested();
        var output = new MemoryStream();
        try
        {
            book.SaveAs(output);
            cancellationToken.ThrowIfCancellationRequested();
            output.Position = 0;
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    private static object[] Values(ExternalReviewExportRow row, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return [row.Team, row.Project, row.ReviewNo, row.ReviewDate.ToDateTime(TimeOnly.MinValue),
            row.StandardReviewPhase, row.ProjectPhase, row.TaskName, row.ResponsibleMember,
            row.CategoryJa, row.CategoryEn ?? "", row.Review ?? "", row.Remark ?? "", row.Id, 1,
            new DateTime(row.ReviewDate.Year, row.ReviewDate.Month, 1),
            ExternalReviewRules.Monday(row.ReviewDate).ToDateTime(TimeOnly.MinValue), row.TaskDetailId];
    }

    public static void ValidateTemplate(XLWorkbook book)
    {
        if (!book.Worksheets.Select(s => s.Name).SequenceEqual(Sheets) ||
            book.Worksheets.Take(5).Any(s => s.Visibility != XLWorksheetVisibility.Visible)) throw InvalidTemplate();
        var raw = book.Worksheet("Reviews");
        if (!raw.Tables.Any(t => t.Name == DataTableName)) throw InvalidTemplate();
        var table = raw.Table(DataTableName);
        if (table.RangeAddress.FirstAddress.RowNumber != 4 || table.RangeAddress.FirstAddress.ColumnNumber != 1 ||
            !table.Fields.Select(f => f.Name).SequenceEqual(Columns) || book.PivotCaches.Count() != 1 ||
            !book.PivotCaches.Single().FieldNames.SequenceEqual(Columns) ||
            book.Worksheet("Field guide").Visibility != XLWorksheetVisibility.Hidden) throw InvalidTemplate();
        foreach (var sheetName in Sheets.Skip(2).Take(3))
        {
            var pivots = book.Worksheet(sheetName).PivotTables.ToArray();
            string[] rowFields = sheetName == "Standard review phase pivot" ? ["Standard review phase"]
                : ["Standard review phase", PrimaryCategoryColumn];
            string[] reportFilters = sheetName == "Category pivot" ? ["Project", "Responsible member"] : ["Team", "Project"];
            if (pivots.Length != 1 || pivots[0].Values.Count() != 1 ||
                !ReferenceEquals(pivots[0].PivotCache, book.PivotCaches.Single()) ||
                pivots[0].Values.Single().SourceName != "Review count" ||
                pivots[0].Values.Single().SummaryFormula != XLPivotSummary.Sum ||
                !pivots[0].RowLabels.Select(f => f.SourceName).SequenceEqual(rowFields) ||
                !pivots[0].ReportFilters.Select(f => f.SourceName).SequenceEqual(reportFilters) ||
                pivots[0].ColumnLabels.SingleOrDefault()?.SourceName != (sheetName == "Weekly analysis" ? "Review week start" : "Review month"))
                throw InvalidTemplate();
        }
    }

    private static InvalidOperationException InvalidTemplate() => new("The Excel report template is incompatible. Please contact your administrator.");

    public static string FileName(ExternalReviewExportData data)
    {
        var scope = data.Filter.ProjectId == 0 ? "All-projects" : data.ProjectScope;
        var safeScope = string.Concat(scope.Where(c => !Path.GetInvalidFileNameChars().Contains(c) && !char.IsControl(c))).Trim();
        if (safeScope.Length > 60) safeScope = safeScope[..60];
        if (safeScope.Length == 0) safeScope = "Project";
        return string.Create(CultureInfo.InvariantCulture,
            $"External-Review_{safeScope}_{data.Filter.Start:yyyyMMdd}-{data.Filter.End:yyyyMMdd}_{data.PreparedAt.ToOffset(TimeSpan.FromMinutes(390)):yyyyMMdd-HHmmss}.xlsx");
    }
}
