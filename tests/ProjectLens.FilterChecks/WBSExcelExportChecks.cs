using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ProjectLens.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

internal static class WBSExcelExportChecks
{
    public static WBSGridDataDTO Fixture()
    {
        WBSPhaseCustomColumnDto Field(int id, string name, string type, bool visible = true) =>
            new() { Id = id, ProjectPhaseId = 101, FieldName = name, DataType = type, ShowInGrid = visible, DisplayOrder = id };
        var definitions = new List<WBSPhaseCustomColumnDto>
        {
            Field(7, "Duplicate", "String"), Field(8, "Duplicate", "String"),
            Field(9, "Units", "Integer"), Field(10, "Hours", "Decimal"),
            Field(11, "Rate", "Double"), Field(12, "Recorded", "DateTime"),
            Field(13, "Precise", "Decimal"), Field(14, "Legacy", "Integer"),
            Field(15, "Hidden secret", "String", false)
        };
        var values = definitions.Select(f => new WBSPhaseCustomColumnDto
        {
            Id = f.Id, FieldName = "Stale label", DataType = "String", Value = f.Id switch
            {
                7 => "=SUM(A1:A2)", 8 => "second value", 9 => "0", 10 => "1.234567",
                11 => "2.75", 12 => "2026-10-02T10:30:00", 13 => "1234567890123456.78",
                14 => "legacy non-number", _ => "SECRET"
            }
        }).Reverse().ToList();
        WBSTaskDetailDTO Detail(int taskId, int phaseId, byte status) => new()
        {
            TaskDetialId = taskId * 1000 + phaseId, TaskId = taskId, ProjectPhaseId = phaseId,
            TaskName = taskId == 1 ? "=Task name" : "Beta", TaskStatus = status,
            AssigneeName = "Assignee", InternalReviewerName = "Reviewer", AssigneePhoto = "PHOTO_URL",
            InternalReviewerPhoto = "PHOTO_URL", PlanStartDate = new(2026, 10, 1), PlanManHour = 3.25m, ActualManHour = 4.75m,
            Remark = "Literal remark", CustomColumns = values
        };
        return new()
        {
            Phases =
            [
                new() { PhaseId = 1, ProjectPhaseId = 101, Name = "Development", Status = false, CustomColumns = definitions },
                new() { PhaseId = 2, ProjectPhaseId = 202, Name = "Testing", Status = false, CustomColumns =
                    [new() { Id = 21, ProjectPhaseId = 202, FieldName = "Count", DataType = "Integer", ShowInGrid = true }] }
            ],
            Rows =
            [
                // Deliberately reverse phase and task order to expose index-based matching.
                new() { TaskId = 2, Phases = [Detail(2, 202, 0), Detail(2, 101, 4)] },
                new() { TaskId = 1, Phases = [new() { TaskId = 1, ProjectPhaseId = 202,
                    CustomColumns = [new() { Id = 21, Value = "99" }] }, Detail(1, 101, 1)] }
            ]
        };
    }

    public static void Run(Action<bool, string> check)
    {
        var data = Fixture();
        var before = JsonSerializer.Serialize(data);
        var defaults = WBSDefaults.WBSColumns.Select(c => (c.Property, c.Visible)).ToArray();
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using var stream = WBSExcelExporter.CreateWorkbook(data, "Selected project");
            check(stream.Position == 0 && stream.Length > 0, "Excel stream is ready to download from its beginning");
            using (var document = SpreadsheetDocument.Open(stream, false))
                check(!new OpenXmlValidator().Validate(document).Any(), "Generated Excel conforms to the Open XML spreadsheet schema");
            stream.Position = 0;
            using var workbook = new XLWorkbook(stream);
            var sheet = workbook.Worksheet("Tasks");
            check(sheet.LastRowUsed()!.RowNumber() == 4 && sheet.LastColumnUsed()!.ColumnNumber() == 31,
                "Excel includes every task, all phases, and only grid-visible custom fields");
            check(sheet.MergedRanges.Any(r => r.RangeAddress.ToString() == "C1:T1") &&
                sheet.MergedRanges.Any(r => r.RangeAddress.ToString() == "U1:AE1") &&
                sheet.MergedRanges.Any(r => r.RangeAddress.ToString() == "B1:B2"),
                "Grouped phase headers span their fields with a single shared task-name column");
            check(sheet.Cell(1, 3).GetString() == "Development" && sheet.Cell(1, 21).GetString() == "Testing",
                "Phase selection in the grid cannot hide Excel phase groups");
            check(sheet.Cell(3, 2).GetString() == "=Task name" && sheet.Cell(4, 2).GetString() == "Beta" &&
                sheet.Cell(3, 1).GetDouble() == 1 && sheet.Cell(4, 1).GetDouble() == 2,
                "Tasks export in stable task-ID order, independently of grid sorting");
            check(sheet.Cell(3, 3).GetString() == "In progress" && sheet.Cell(4, 3).GetString() == "Cancelled" &&
                sheet.Cell(4, 21).GetString() == "Not started", "Phase values map by ID and statuses export as readable labels");
            check(sheet.Range(3, 21, 3, 31).Cells().All(c => c.IsEmpty()),
                "Missing task phases stay blank, including placeholder custom values");
            check(sheet.Cell(2, 12).GetString() == "Duplicate" && sheet.Cell(2, 13).GetString() == "Duplicate" &&
                sheet.Cell(3, 12).GetString() == "=SUM(A1:A2)" && sheet.Cell(3, 13).GetString() == "second value",
                "Duplicate custom labels retain distinct field-ID values and configured order");
            check(!sheet.CellsUsed().Any(c => c.HasFormula), "Task names and custom text are literal values, never Excel formulas");
            check(!sheet.CellsUsed().Any(c => c.GetString().Contains("PHOTO") || c.GetString().Contains("SECRET") ||
                c.GetString() == "Photo" || c.GetString() == "Hidden secret"), "Photos and hidden custom fields are excluded from Excel");
            check(sheet.Cell(3, 5).DataType == XLDataType.DateTime && sheet.Cell(3, 5).GetDateTime() == new DateTime(2026, 10, 1) &&
                sheet.Cell(3, 6).IsEmpty() && sheet.Cell(3, 9).GetDouble() == 3.25 &&
                sheet.Cell(3, 10).DataType == XLDataType.Number && sheet.Cell(3, 10).GetDouble() == 4.75 &&
                sheet.Cell(2, 9).GetString() == "Man-hour Plan" && sheet.Cell(2, 10).GetString() == "Man-hour Actual",
                "Dates and separate planned and actual hours export as typed Excel values while null dates stay blank");
            check(sheet.Cell(3, 14).DataType == XLDataType.Number && sheet.Cell(3, 14).GetDouble() == 0 &&
                sheet.Cell(3, 15).GetDouble() == 1.234567 && sheet.Cell(3, 16).GetDouble() == 2.75 &&
                sheet.Cell(3, 15).GetFormattedString(CultureInfo.InvariantCulture) == "1.234567",
                "Custom numbers retain zero and fractional precision independently of server culture");
            check(sheet.Cell(3, 17).DataType == XLDataType.DateTime &&
                sheet.Cell(3, 17).GetDateTime() == new DateTime(2026, 10, 2, 10, 30, 0), "Custom date-time values retain their time");
            check(sheet.Cell(3, 18).DataType == XLDataType.Text && sheet.Cell(3, 18).GetString() == "1234567890123456.78" &&
                sheet.Cell(3, 19).GetString() == "legacy non-number", "High-precision and invalid legacy custom numbers are preserved as text");
            check(sheet.SheetView.SplitRow == 2 && sheet.SheetView.SplitColumn == 2,
                "Excel freezes both header rows and shared task columns");
            check(before == JsonSerializer.Serialize(data) && defaults.SequenceEqual(WBSDefaults.WBSColumns.Select(c => (c.Property, c.Visible))),
                "Export leaves source DTOs and shared grid definitions unchanged");
            var samplePath = Path.Combine(AppContext.BaseDirectory, "Grouped-phases-sample.xlsx");
            workbook.SaveAs(samplePath);
            Console.WriteLine($"Excel sample: {samplePath}");
        }
        finally { CultureInfo.CurrentCulture = culture; }

        check(WBSExcelExporter.FileName(" A/B:*?\"<>|. ", 1, new(2026, 10, 2, 12, 30, 0)) ==
            "A_B________WBS_20261002_123000.xlsx", "Excel filenames remove unsafe filename characters");
        check(WBSExcelExporter.FileName("   ", 7, new(2026, 10, 2)) == "Project_7_WBS_20261002_000000.xlsx",
            "Blank project names have a stable download filename");
        check(WBSExcelExporter.FileName("Selected project", 7, new(2026, 10, 3), filtered: true) ==
            "Selected project_WBS_Filtered_20261003_000000.xlsx", "Filtered Excel filenames clearly identify their scope");
        using (var orderedStream = WBSExcelExporter.CreateWorkbook(Fixture(), "Filtered", preserveRowOrder: true))
        using (var orderedWorkbook = new XLWorkbook(orderedStream))
            check(orderedWorkbook.Worksheet(1).Cell(3, 2).GetString() == "Beta" &&
                orderedWorkbook.Worksheet(1).Cell(4, 2).GetString() == "=Task name",
                "Preserving input order does not re-sort filtered rows by task ID");
        using var empty = WBSExcelExporter.CreateWorkbook(new(), "Empty project");
        using var emptyWorkbook = new XLWorkbook(empty);
        check(emptyWorkbook.Worksheet(1).Cell(1, 1).GetString() == "No." &&
            emptyWorkbook.Worksheet(1).Cell(1, 2).GetString() == "Task name" &&
            emptyWorkbook.Worksheet(1).MergedRanges.Count == 2,
            "An empty project produces a valid workbook with headers");
        var invalid = Fixture();
        invalid.Phases[1].ProjectPhaseId = 101;
        var rejected = false;
        try { using var ignored = WBSExcelExporter.CreateWorkbook(invalid, "Invalid"); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected, "Duplicate project phase IDs are rejected rather than mixing columns");
    }
}
