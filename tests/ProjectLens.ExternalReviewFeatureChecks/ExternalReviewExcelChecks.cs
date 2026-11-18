using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using ProjectLens.Services;
using ProjectLens.Shared.DTOs;

internal static class ExternalReviewExcelChecks
{
    public static void Run(Action<bool, string> check)
    {
        using (var resource = typeof(ExternalReviewExcelExporter).Assembly.GetManifestResourceStream(ExternalReviewExcelExporter.ResourceName)!)
        using (var template = new XLWorkbook(resource))
        {
            ExternalReviewExcelExporter.ValidateTemplate(template);
            check(template.Worksheet("Reviews").Table("ReviewData").DataRange.RowCount() == 1 &&
                template.Worksheet("Reviews").Cell("N5").GetValue<int>() == 0, "Base template contains only one blank insertion row with count zero");
            template.Worksheet("Weekly analysis").Name = "Broken weekly sheet";
            try { ExternalReviewExcelExporter.ValidateTemplate(template); throw new Exception("Malformed template accepted"); }
            catch (InvalidOperationException) { check(true, "Template contract rejects missing/renamed report sheets"); }
            template.Worksheet("Broken weekly sheet").Name = "Weekly analysis";
            template.Worksheet("Category pivot").PivotTables.Single().RowLabels.Clear();
            try { ExternalReviewExcelExporter.ValidateTemplate(template); throw new Exception("Broken category analysis accepted"); }
            catch (InvalidOperationException) { check(true, "Template contract rejects incorrect pivot row dimensions"); }
        }
        var data = new ExternalReviewExportData(new(0, new(2026,12,1), new(2027,1,31)), "All accessible projects", "Search: 日本語",
            new(2026,12,31,18,0,0,TimeSpan.Zero),
            [new(101,1,"Review team","Project A","001",new(2026,12,31),"製造","Development","TASK-001","Saved member","ロジックの誤り",null,
                "=HYPERLINK(\"https://example.invalid\",\"literal\")","+literal",501),
             new(102,2,"Review team","Project B","001",new(2027,1,3),"単体テスト","Test","TASK-001","Another member","テスト", "Test",
                "日本語 review\nsecond line",null,502),
             new(103,1,"Review team","Project A","003",new(2027,1,4),"製造","Development","TASK-002","Saved member","ロジックの誤り",null,null,null,503)]);
        using var stream = ExternalReviewExcelExporter.CreateWorkbook(data);
        using (var book = new XLWorkbook(stream))
        {
            var raw = book.Worksheet("Reviews"); var table = raw.Table("ReviewData");
            check(table.RangeAddress.ToStringRelative() == "A4:Q7", "Export replaces insertion row and resizes ReviewData to exactly the review rows");
            check(table.Theme == XLTableTheme.TableStyleLight21 && table.ShowAutoFilter, "Export preserves White / Table Style Light 21 and filters");
            check(raw.Cell("C5").DataType == XLDataType.Text && raw.Cell("C5").GetString() == "001" && raw.Cell("C6").GetString() == "001",
                "Text Review Nos preserve leading zeroes and duplicates in different projects");
            check(raw.Cell("D5").DataType == XLDataType.DateTime && raw.Cell("O5").GetDateTime() == new DateTime(2026,12,1), "Review dates and month helpers are genuine Excel dates");
            check(raw.Cell("P5").GetDateTime() == new DateTime(2026,12,28) && raw.Cell("P6").GetDateTime() == new DateTime(2026,12,28) &&
                raw.Cell("P7").GetDateTime() == new DateTime(2027,1,4), "Weekly helpers keep Sunday in the prior Monday week across a year boundary");
            check(raw.Cell("K5").GetString() == data.Rows[0].Review && !raw.Cell("K5").HasFormula && !raw.Cell("L5").HasFormula,
                "Formula-like user content is exported as literal text");
            check(raw.Cell("K6").GetString() == data.Rows[1].Review && raw.Cell("J5").IsEmpty() && raw.Cell("K7").IsEmpty(),
                "Unicode, line breaks and missing optional values survive export");
            check(raw.Range("N5:N7").Cells().Sum(c=>c.GetValue<int>()) == 3 && raw.Cell("M7").GetValue<int>() == 103 && raw.Cell("Q7").GetValue<int>() == 503,
                "Review count and identity helpers match the exported records");
            check(Enumerable.Range(1,17).All(c=>raw.Cell(7,c).Style.Border.RightBorder==XLBorderStyleValues.Thin) &&
                Enumerable.Range(13,5).All(c=>raw.Column(c).IsHidden), "All populated rows retain vertical separators and hidden helper columns");
            check(raw.SheetView.SplitRow == 4 && raw.SheetView.SplitColumn == 3, "Frozen header rows and first three columns are preserved");
            var info = book.Worksheet("Report information");
            check(info.Cell("C5").GetString() == data.ProjectScope && info.Cell("C7").GetString() == data.AppliedFilters && info.Cell("C9").GetValue<int>() == 3,
                "Report information contains the actual scope, filters and review count");
            check(info.Cell("C8").GetDateTime() == new DateTime(2027,1,1,0,30,0), "Prepared time uses Myanmar time, including midnight rollover");
            check(book.Worksheets.Count(w=>w.Visibility==XLWorksheetVisibility.Visible)==5 && !book.Worksheets.Any(w=>w.Name=="Summary"),
                "Export keeps five visible report sheets without adding a Summary sheet");
            ExternalReviewExcelExporter.ValidateTemplate(book);
        }
        stream.Position=0;
        using (var doc=SpreadsheetDocument.Open(stream,false))
        {
            var errors=new OpenXmlValidator(FileFormatVersions.Office2016).Validate(doc).ToArray();
            check(errors.Length==0,"Generated workbook has zero Open XML validation errors: "+string.Join("; ",errors.Take(2).Select(e=>e.Description)));
            var wb=doc.WorkbookPart!;
            check(wb.WorksheetParts.SelectMany(p=>p.PivotTableParts).Count()==3 && wb.PivotTableCacheDefinitionParts.Count()==1,
                "Three pivots share one exported data cache");
            var cache=wb.PivotTableCacheDefinitionParts.Single();
            check(cache.PivotCacheDefinition.RefreshOnLoad?.Value==true && cache.PivotCacheDefinition.SaveData?.Value==true,
                "Saved workbook requests Excel refresh on open and retains source data");
            var records=cache.PivotTableCacheRecordsPart!.PivotCacheRecords;
            check(records.ChildElements.Count==3,"Pivot cache contains exactly the exported records without the blank insertion row");
            check(cache.PivotCacheDefinition.CacheSource!.GetFirstChild<WorksheetSource>()!.Name?.Value=="ReviewData",
                "Pivot source follows the named ReviewData table");
        }
        var invalid=data with {Rows=[]};
        try { using var ignored=ExternalReviewExcelExporter.CreateWorkbook(invalid);throw new Exception("Empty export accepted"); }
        catch(InvalidOperationException){check(true,"Empty export cannot fabricate a review");}
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        try { using var ignored=ExternalReviewExcelExporter.CreateWorkbook(data,cancel.Token);throw new Exception("Cancelled export accepted"); }
        catch(OperationCanceledException){check(true,"Workbook generation honors cancellation");}
        check(!ExternalReviewExcelExporter.FileName(data with {ProjectScope="Bad / Name:*?",Filter=data.Filter with {ProjectId=1}})
            .Any(c=>Path.GetInvalidFileNameChars().Contains(c)),"Export filenames remove filesystem-invalid project-name characters");
    }
}
