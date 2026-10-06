using System.Globalization;
using System.Reflection;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;

if (args.Contains("--profile-checks"))
{
    await ProfileChecks.RunAsync();
    return;
}

if (args.Contains("--holiday-upload-fixtures"))
{
    HolidayChecks.WriteBrowserFixtures();
    return;
}

if (args.Contains("--holiday-database-checks"))
{
    try { await HolidayDatabaseChecks.RunAsync(); }
    catch (Exception ex) { Console.Error.WriteLine("Holiday SQL checks failed: " + ex.GetBaseException().Message); Environment.ExitCode = 1; }
    return;
}

if (args.Contains("--holiday-browser-preview"))
{
    await HolidayBrowserPreview.RunAsync();
    return;
}

if (args.Contains("--progress-preview"))
{
    await WBSProgressPreview.WriteAsync();
    return;
}

if (args.Contains("--phase-removal-database-checks"))
{
    try { await WBSPhaseRemovalDatabaseChecks.RunAsync(); }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Phase removal database checks failed: " + ex.GetBaseException().Message);
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Contains("--removal-database-checks"))
{
    try { await WBSRemovalDatabaseChecks.RunAsync(); }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Removal database checks failed: " + ex.GetBaseException().Message);
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Contains("--database-checks"))
{
    try { await WBSDatabaseChecks.RunAsync(); }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Database checks failed: " + ex.GetBaseException().Message);
        Environment.ExitCode = 1;
    }
    return;
}

// Exercise the actual page methods without a database or running browser.
var page = new TaskDetails();
const BindingFlags instanceMethods = BindingFlags.Instance | BindingFlags.NonPublic;
var pageType = typeof(TaskDetails);
var filters = (Dictionary<string, string>)pageType.GetField("columnFilters", instanceMethods)!.GetValue(page)!;
var applyFiltering = pageType.GetMethod("ApplyFiltering", instanceMethods)!;
var formatNumber = pageType.GetMethod("FormatNumericColumn", instanceMethods)!;
var parseNumber = pageType.GetMethod("ParseNullableDecimal", instanceMethods)!;
var changeFilter = pageType.GetMethod("OnColumnFilterChanged", instanceMethods)!;
int passed = 0;

void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + name);
    passed++;
    Console.WriteLine("PASS: " + name);
}

if (args.Contains("--holiday-checks"))
{
    await HolidayChecks.RunAsync(Check);
    Console.WriteLine($"All {passed} holiday checks passed.");
    return;
}

if (args.Contains("--cancellation-checks"))
{
    WBSRowEditingChecks.CheckCancelledPhases(Check);
    await WBSFirstLoadChecks.CheckCancelledPhaseEditingAsync(Check);
    Console.WriteLine($"All {passed} cancellation checks passed.");
    return;
}

void CheckRows(string name, List<WBSGridRowDTO> rows, int[] expected, params (string Key, string Value)[] bounds)
{
    filters.Clear();
    foreach (var (key, value) in bounds) filters[key] = value;
    var query = (IQueryable<WBSGridRowDTO>)applyFiltering.Invoke(page,
        [rows.AsQueryable(), null, FilterCaseSensitivity.CaseInsensitive])!;
    var actual = query.Select(row => row.TaskId).OrderBy(id => id).ToArray();
    Check(actual.SequenceEqual(expected.OrderBy(id => id)), name +
        $" (expected {string.Join(',', expected)}, got {string.Join(',', actual)})");
}

WBSGridRowDTO Row(int id, decimal? hours, string? custom = null, string dataType = "Number") => new()
{
    TaskId = id,
    Phases = [new WBSTaskDetailDTO
    {
        PlanManHour = hours,
        ActualManHour = hours.HasValue ? hours * 2 : null,
        TaskName = "Task " + id,
        PlanStartDate = new DateTime(2026, 9, id),
        CustomColumns = [new WBSPhaseCustomColumnDto
        {
            Id = 41,
            FieldName = "Estimated_Hours",
            DataType = dataType,
            Value = custom
        }]
    }]
};

var rows = new List<WBSGridRowDTO>
{
    Row(1, null, ""), Row(2, 0m, "0"), Row(3, -1m, "-1"),
    Row(4, 1.5m, "1.5"), Row(5, 2m, "2"), Row(6, 10m, "10"), Row(7, 3m, "10h")
};

CheckRows("No bounds preserve all rows", rows, [1, 2, 3, 4, 5, 6, 7]);
CheckRows("Built-in inclusive decimal range", rows, [4, 5],
    ("PlanManHour_0_from", "1.5"), ("PlanManHour_0_to", "2"));
CheckRows("Minimum only", rows, [5, 6, 7], ("PlanManHour_0_from", "2"));
CheckRows("Maximum only excludes missing values", rows, [2, 3, 4, 5], ("PlanManHour_0_to", "2"));
CheckRows("Exact zero excludes missing values", rows, [2],
    ("PlanManHour_0_from", "0"), ("PlanManHour_0_to", "0"));
CheckRows("Negative range", rows, [3], ("PlanManHour_0_to", "-0.5"));
CheckRows("Reversed bounds return no rows", rows, [],
    ("PlanManHour_0_from", "5"), ("PlanManHour_0_to", "2"));
CheckRows("Invalid bound does not fall back to text", rows, [], ("PlanManHour_0_to", "bad"));
CheckRows("Actual hours filter independently with an inclusive decimal range", rows, [4, 5],
    ("ActualManHour_0_from", "3"), ("ActualManHour_0_to", "4"));
CheckRows("Actual zero excludes missing values", rows, [2],
    ("ActualManHour_0_from", "0"), ("ActualManHour_0_to", "0"));
CheckRows("Planned and actual hour filters combine", rows, [5],
    ("PlanManHour_0_to", "2"), ("ActualManHour_0_from", "4"));
CheckRows("Custom field underscores and both bounds", rows, [4, 5],
    ("Estimated_Hours_0_from", "1.5"), ("Estimated_Hours_0_to", "2"));
CheckRows("Malformed custom numbers do not pass Max 2", rows, [2, 3, 4, 5],
    ("Estimated_Hours_0_to", "2"));

foreach (var dataType in new[] { "Number", " number ", "Integer", "Decimal", "Double", " int ", "float" })
{
    var customRows = new List<WBSGridRowDTO>
    {
        Row(1, null, "2", dataType), Row(2, null, "10", dataType),
        Row(3, null, "10h", dataType), Row(4, null, "", dataType)
    };
    CheckRows(dataType + " custom values compare numerically", customRows, [1],
        ("Estimated_Hours_0_to", "2"));
}

var twoPhases = new List<WBSGridRowDTO> { Row(1, 10m), Row(2, 2m) };
twoPhases[0].Phases.Add(new WBSTaskDetailDTO { PlanManHour = 2m });
twoPhases[1].Phases.Add(new WBSTaskDetailDTO { PlanManHour = 10m });
CheckRows("Bound uses the selected phase", twoPhases, [1], ("PlanManHour_1_to", "2"));
CheckRows("Multiple phase bounds combine with AND", twoPhases, [1],
    ("PlanManHour_0_from", "5"), ("PlanManHour_1_to", "2"));
CheckRows("Missing phase values are excluded", rows, [], ("PlanManHour_1_to", "2"));
CheckRows("Text filtering still works alongside numbers", rows, [4],
    ("TaskName_0", "Task 4"), ("PlanManHour_0_from", "1"));
CheckRows("Date ranges retain their existing behavior", rows, [4, 5],
    ("PlanStartDate_0_from", "2026-09-04"), ("PlanStartDate_0_to", "2026-09-05"));

var numberColumn = WBSDefaults.WBSColumns.Single(column => column.Property == "PlanManHour");
var actualHoursColumn = WBSDefaults.WBSColumns.Single(column => column.Property == "ActualManHour");
Check(actualHoursColumn.Visible && actualHoursColumn.IsNumeric &&
      decimal.Parse((string)formatNumber.Invoke(page, [actualHoursColumn, rows[3].Phases[0]])!, CultureInfo.InvariantCulture) == 3m,
    "Actual hours have a visible numeric column and display their own value");
Check((string)formatNumber.Invoke(page, [numberColumn, rows[0].Phases[0]])! == "",
    "Missing number displays blank");
Check((string)formatNumber.Invoke(page, [numberColumn, rows[1].Phases[0]])! == "0",
    "Actual zero still displays zero");

var originalCulture = CultureInfo.CurrentCulture;
try
{
    foreach (var culture in new[] { "en-US", "de-DE", "fr-FR" })
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        filters.Clear();
        await (Task)changeFilter.Invoke(page, ["PlanManHour_0_from", 1.5m])!;
        Check(filters["PlanManHour_0_from"] == "1.5", culture + " serializes bound invariantly");
        Check((decimal?)parseNumber.Invoke(page, [filters["PlanManHour_0_from"]]) == 1.5m,
            culture + " restores the decimal input");
        CheckRows(culture + " filters built-in and custom decimals consistently", rows, [4, 5],
            ("PlanManHour_0_from", "1.5"), ("Estimated_Hours_0_to", "2"));
    }

    pageType.GetField("allWBSPhases", instanceMethods)!.SetValue(page,
        new List<WBSPhaseDTO> { new()
        {
            PhaseId = 1, ProjectPhaseId = 101, Name = "Development",
            CustomColumns = [new WBSPhaseCustomColumnDto
            {
                Id = 41, ProjectPhaseId = 101, FieldName = "Estimated_Hours",
                DataType = "Decimal", ShowInGrid = true
            }]
        } });
    pageType.GetField("allWBSTasks", instanceMethods)!.SetValue(page, new List<WBSGridRowDTO>());
    pageType.GetMethod("BuildPhaseColumns", instanceMethods)!.Invoke(page, null);
    var columns = (List<(GridColumn Column, int PhaseIndex)>)pageType
        .GetField("cachedPhaseColumns", instanceMethods)!.GetValue(page)!;
    Check(columns.Any(entry => entry.Column.CustomFieldId == 41 && entry.Column.Visible),
        "Custom columns come from phase definitions when there are no task rows");

    CheckRows("Custom numeric range uses field ID", rows, [4, 5],
        ("CustomField_41_0_from", "1.5"), ("CustomField_41_0_to", "2"));
    var applySorting = pageType.GetMethod("ApplySorting", instanceMethods)!;
    var sorted = (IQueryable<WBSGridRowDTO>)applySorting.Invoke(page,
        [rows.Where(row => row.TaskId is 4 or 5 or 6).AsQueryable(), "CustomField_41_0 desc"])!;
    Check(sorted.Select(row => row.TaskId).SequenceEqual([6, 5, 4]),
        "Custom numeric sorting uses field ID");
    var actualSortRows = rows.Where(row => row.TaskId is 4 or 5 or 6).Select(row => row.Clone()).ToList();
    foreach (var row in actualSortRows)
        row.Phases[0].ActualManHour = row.TaskId switch { 4 => 10, 5 => 1, _ => 2 };
    sorted = (IQueryable<WBSGridRowDTO>)applySorting.Invoke(page,
        [actualSortRows.AsQueryable(), "ActualManHour_0 desc"])!;
    Check(sorted.Select(row => row.TaskId).SequenceEqual([4, 6, 5]),
        "Actual hours sort as numbers independently of planned hours");

    var sameNames = new List<WBSGridRowDTO> { Row(1, null), Row(2, null) };
    foreach (var row in sameNames)
        row.Phases[0].CustomColumns =
        [
            new() { Id = 51, FieldName = "TaskName", DataType = "String", Value = "first" },
            new() { Id = 52, FieldName = "TaskName", DataType = "String", Value = row.TaskId == 1 ? "wanted" : "other" }
        ];
    CheckRows("Custom ID filters distinguish duplicate labels and built-in names", sameNames, [1],
        ("CustomField_52_0", "wanted"));

    await (Task)changeFilter.Invoke(page, ["PlanManHour_0_from", null!])!;
    Check(!filters.ContainsKey("PlanManHour_0_from"), "Clearing an input removes its bound");
}
finally
{
    CultureInfo.CurrentCulture = originalCulture;
    await page.DisposeAsync();
}

await WBSStructureChecks.RunAsync(Check);
WBSRowEditingChecks.Run(Check);
WBSAssigneeChecks.Run(Check);
WBSPhaseCreationChecks.Run(Check);
WBSPhaseRemovalChecks.Run(Check);
WBSProgressChecks.Run(Check);
await WorkingCalendarChecks.RunAsync(Check);
await WBSFirstLoadChecks.RunAsync(Check);
WBSExcelExportChecks.Run(Check);
await CustomFieldTypeChecks.RunAsync(Check);
Console.WriteLine($"All {passed} WBS checks passed.");
