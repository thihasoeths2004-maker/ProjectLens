using System.Globalization;
using System.Reflection;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Components;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Services;
using ProjectLens.Components.Features.Projects.Pages;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Domain.Entities;
using ProjectLens.Domain.Enums;
using ProjectLens.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;

internal static class CustomFieldTypeChecks
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static async Task RunAsync(Action<bool, string> check)
    {
        var fields = new List<WBSPhaseCustomColumnDto>
        {
            new() { Id = 1, FieldName = "Description", DataType = "Text", IsRequired = true, ShowInGrid = true },
            new() { Id = 2, FieldName = "Amount", DataType = "Number", IsRequired = true, ShowInGrid = true },
            new() { Id = 3, FieldName = "Recorded", DataType = "Date", IsRequired = true, ShowInGrid = true },
            new() { Id = 4, FieldName = "Approved", DataType = "Boolean", IsRequired = true, ShowInGrid = true }
        };
        var columns = new List<GridColumn>();
        WBSDefaults.AddCustomColumns(fields, columns);
        check(columns.Select(column => column.Col_Type).SequenceEqual(
                [GridColumnType.Text, GridColumnType.Number, GridColumnType.DateTime, GridColumnType.Boolean]) &&
              columns.Select(column => column.DataType).SequenceEqual([typeof(string), typeof(decimal?), typeof(DateTime?), typeof(bool?)]),
            "The four new custom types select matching WBS controls and CLR types");
        check(CustomFieldTypes.Supported.SequenceEqual(["Text", "Number", "Date", "Boolean"]) &&
              CustomFieldTypes.Normalize("String") == "Text" && CustomFieldTypes.Normalize("Double") == "Number" &&
              CustomFieldTypes.Normalize("Integer") == "Number" && CustomFieldTypes.Normalize("Decimal") == "Number" &&
              CustomFieldTypes.Normalize("DateTime") == "Date",
            "Configuration offers exactly four types and accepts stored old type names");

        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (var name in new[] { "en-US", "de-DE", "fr-FR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                check(CustomFieldTypes.TryNormalize("Number", "123456789.0123456789", out var number) && number == "123456789.0123456789" &&
                      CustomFieldTypes.TryNormalize("Date", "2026-10-02T18:30:00", out var date) && date == "2026-10-02" &&
                      CustomFieldTypes.TryNormalize("Boolean", "FALSE", out var boolean) && boolean == "false",
                    name + " serializes numbers, date-only values, and False invariantly");
                check(!CustomFieldTypes.TryNormalize("Number", "NaN", out _) &&
                      !CustomFieldTypes.TryNormalize("Number", "Infinity", out _) &&
                      !CustomFieldTypes.TryNormalize("Number", "12h", out _) &&
                      !CustomFieldTypes.TryNormalize("Date", "2026-02-30", out _) &&
                      !CustomFieldTypes.TryNormalize("Boolean", "maybe", out _),
                    name + " rejects malformed typed custom values");
            }
        }
        finally { CultureInfo.CurrentCulture = culture; }
        var values = new Dictionary<int, string?> { [1] = "=Literal text", [2] = "0", [3] = "2026-10-02", [4] = "false" };
        var normalized = CustomFieldTypes.NormalizeValues(fields, values);
        check(normalized[2] == "0" && normalized[4] == "false", "Zero and False satisfy required custom fields");
        values[4] = null;
        Reject(() => CustomFieldTypes.NormalizeValues(fields, values), "Required Boolean distinguishes empty from False", check);
        values[4] = "false";
        values[99] = "foreign";
        Reject(() => CustomFieldTypes.NormalizeValues(fields, values), "Creation rejects fields from another task phase", check);
        values.Remove(99);
        var phaseValues = new WBSPhaseValuesDTO
        {
            AssigneeId = 1, TaskStatus = 0, PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 2),
            CustomValues = normalized.ToDictionary(entry => entry.Key, entry => (string?)entry.Value)
        };
        check(WBSRowEditing.Validate(phaseValues, fields).Count == 0, "WBS saving accepts all four typed custom values");
        phaseValues.CustomValues[4] = "not a boolean";
        check(WBSRowEditing.ValidateFields(phaseValues, fields).Single().Property == "CustomField_4",
            "Boolean validation targets the exact custom editor");
        CheckQueries(check);
        CheckExcel(fields, check);
        await CheckConfigurationAsync(check);
        await CheckTaskCreationAsync(check);
    }

    private static void CheckQueries(Action<bool, string> check)
    {
        var page = new TaskDetails();
        var filters = (Dictionary<string, string>)typeof(TaskDetails).GetField("columnFilters", Flags)!.GetValue(page)!;
        var filtering = typeof(TaskDetails).GetMethod("ApplyFiltering", Flags)!;
        var sorting = typeof(TaskDetails).GetMethod("ApplySorting", Flags)!;
        List<WBSGridRowDTO> Rows(string type, params string?[] values) => values.Select((value, index) => new WBSGridRowDTO
        {
            TaskId = index + 1, Phases = [new() { CustomColumns = [new() { Id = 41, DataType = type, Value = value }] }]
        }).ToList();
        int[] Filter(List<WBSGridRowDTO> rows, params (string Key, string Value)[] entries)
        {
            filters.Clear();
            foreach (var (key, value) in entries) filters[key] = value;
            return ((IQueryable<WBSGridRowDTO>)filtering.Invoke(page, [rows.AsQueryable(), null, FilterCaseSensitivity.CaseInsensitive])!)
                .Select(row => row.TaskId).ToArray();
        }
        int[] Sort(List<WBSGridRowDTO> rows, string direction) =>
            ((IQueryable<WBSGridRowDTO>)sorting.Invoke(page, [rows.AsQueryable(), "CustomField_41_0 " + direction])!)
                .Select(row => row.TaskId).ToArray();
        var booleans = Rows("Boolean", "true", "false", null, "not false", "FALSE");
        check(Filter(booleans, ("CustomField_41_0", "false")).SequenceEqual([2, 5]),
            "Boolean False filtering uses equality and excludes empty and malformed values");
        check(Filter(booleans, ("CustomField_41_0", "true")).SequenceEqual([1]) &&
              Filter(booleans, ("CustomField_41_0", "invalid")).Length == 0 && Filter(booleans).Length == 5,
            "Boolean filtering supports True, invalid filter rejection, and clearing to all rows");
        check(Sort(booleans, "asc").SequenceEqual([3, 4, 2, 5, 1]) && Sort(booleans, "desc").SequenceEqual([1, 2, 5, 3, 4]),
            "Boolean sorting compares False before True and handles malformed values as missing");
        var numbers = Rows("Number", "10", "2.5", "bad", null, "0", "-1");
        check(Sort(numbers, "asc").SequenceEqual([3, 4, 6, 5, 2, 1]),
            "Number sorting is numeric and never compares invalid text to decimals");
        check(Filter(numbers, ("CustomField_41_0_from", "0"), ("CustomField_41_0_to", "2.5")).SequenceEqual([2, 5]),
            "Number ranges include fractional boundaries and zero while excluding missing values");
        var dates = Rows("Date", "12/01/2026", "2/10/2026", "2026-02-10T23:30:00", null, "bad");
        check(Sort(dates, "asc").SequenceEqual([4, 5, 2, 3, 1]), "Date sorting is chronological and ignores time for Date fields");
        check(Filter(dates, ("CustomField_41_0_from", "2026-02-10"), ("CustomField_41_0_to", "2026-02-10")).SequenceEqual([2, 3]) &&
              Filter(dates, ("CustomField_41_0_from", "invalid")).Length == 0,
            "Date ranges include both boundaries regardless of stored time and reject invalid bounds");
        var text = Rows("Text", "10", "2", "ALPHA", "alpha two");
        check(Filter(text, ("CustomField_41_0", "alpha")).SequenceEqual([3, 4]) && Sort(text, "asc").Take(2).SequenceEqual([1, 2]),
            "Text filtering is case-insensitive and text sorting keeps numeric-looking text literal");
        var change = typeof(TaskDetails).GetMethod("OnColumnFilterChangedImmediate", Flags)!;
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            ((Task)change.Invoke(page, ["CustomField_41_0_from", new DateTime(2026, 10, 2)])!).GetAwaiter().GetResult();
            check(filters["CustomField_41_0_from"] == "2026-10-02", "Date filter serialization is independent of browser/server culture");
            ((Task)change.Invoke(page, ["CustomField_41_0", false])!).GetAwaiter().GetResult();
            check(filters["CustomField_41_0"] == "false", "Selecting False retains an active Boolean filter");
            ((Task)change.Invoke(page, ["CustomField_41_0", null])!).GetAwaiter().GetResult();
            check(!filters.ContainsKey("CustomField_41_0"), "Clearing Boolean selection removes its filter");
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    private static void CheckExcel(List<WBSPhaseCustomColumnDto> fields, Action<bool, string> check)
    {
        var data = new WBSGridDataDTO
        {
            Phases = [new() { ProjectPhaseId = 101, Name = "Typed fields", CustomColumns = fields }],
            Rows = [new() { TaskId = 1, Phases = [new()
            {
                TaskDetialId = 501, ProjectPhaseId = 101, CustomColumns =
                [new() { Id = 1, Value = "=Literal text" }, new() { Id = 2, Value = "2.75" },
                 new() { Id = 3, Value = "2026-10-02T18:30:00" }, new() { Id = 4, Value = "false" }]
            }] }]
        };
        using var stream = WBSExcelExporter.CreateWorkbook(data, "Types");
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        int Column(string title) => sheet.Row(2).CellsUsed().Single(cell => cell.GetString() == title).Address.ColumnNumber;
        check(sheet.Cell(3, Column("Description")).DataType == XLDataType.Text &&
              sheet.Cell(3, Column("Description")).GetString() == "=Literal text" && !sheet.CellsUsed().Any(cell => cell.HasFormula),
            "Text custom values export literally, including formula-looking content");
        check(sheet.Cell(3, Column("Amount")).DataType == XLDataType.Number && sheet.Cell(3, Column("Amount")).GetDouble() == 2.75 &&
              sheet.Cell(3, Column("Recorded")).GetDateTime() == new DateTime(2026, 10, 2) &&
              sheet.Cell(3, Column("Recorded")).Style.DateFormat.Format == "yyyy-mm-dd" &&
              sheet.Cell(3, Column("Approved")).DataType == XLDataType.Boolean && !sheet.Cell(3, Column("Approved")).GetBoolean(),
            "Number, Date, and Boolean custom fields export as native Excel cell types, including False");
    }

    private static async Task CheckConfigurationAsync(Action<bool, string> check)
    {
        var repository = new FieldRepository();
        var service = new ProjectPhaseCustomFieldService(repository);
        await service.CreateAsync(new() { ProjectPhaseId = 101, FieldName = "Amount", DataType = " decimal " });
        check(repository.Fields.Single().DataType == "Number", "Saving an old type name writes the canonical new configuration type");
        repository.Fields[0].DataType = "DateTime";
        check((await service.GetByIdAsync(1))!.DataType == "Date" && repository.Fields[0].DataType == "DateTime",
            "Reading old configuration displays the new type without rewriting the database");
        try { await service.CreateAsync(new() { DataType = "Unsupported" }); check(false, "Unsupported configuration type should fail"); }
        catch (InvalidOperationException) { check(repository.Fields.Count == 1, "Unsupported configuration types fail before saving"); }
    }

    private static async Task CheckTaskCreationAsync(Action<bool, string> check)
    {
        var page = new TaskCreate();
        var service = new CreationService();
        var notifications = new NotificationService();
        var model = new TaskCreateDto { Name = "Typed task", ProjectId = 1, Phases =
            [new() { ProjectPhaseId = 101, PhaseName = "Development", PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 2) }] };
        void Set(string property, object value) => typeof(TaskCreate).GetProperty(property, Flags)!.SetValue(page, value);
        Set("TaskPhaseEntryService", service);
        Set("NotificationService", notifications);
        Set("Navigation", new CreationNavigation());
        Set("Model", model);
        Set("PhaseFields", new Dictionary<int, List<ProjectPhaseCustomFieldDto>> { [101] =
            [new() { Id = 1, FieldName = "Description", DataType = "Text", IsRequired = true },
             new() { Id = 2, FieldName = "Amount", DataType = "Number", IsRequired = true },
             new() { Id = 3, FieldName = "Recorded", DataType = "Date", IsRequired = true },
             new() { Id = 4, FieldName = "Approved", DataType = "Boolean", IsRequired = true }] });
        object Value(int id) => typeof(TaskCreate).GetMethod("GetCustomValue", Flags)!.Invoke(page, [model.Phases[0], id])!;
        void Put(int id, string property, object value) { var entry = Value(id); entry.GetType().GetProperty(property)!.SetValue(entry, value); }
        Put(1, "TextValue", "Literal");
        Put(2, "NumberValue", 123456789.0123456789m);
        Put(3, "DateValue", new DateTime(2026, 10, 2, 18, 30, 0));
        async Task Save() => await (Task)typeof(TaskCreate).GetMethod("Save", Flags)!.Invoke(page, null)!;
        await Save();
        check(service.Saved == null && notifications.Messages.Last().Detail!.Contains("Approved is required"),
            "Task creation requires an explicit Boolean selection rather than defaulting it to False");
        Put(4, "BooleanValue", false);
        await Save();
        check(ReferenceEquals(service.Saved, model) && model.CustomValues[1] == "Literal" &&
              model.CustomValues[2] == "123456789.0123456789" && model.CustomValues[3] == "2026-10-02" && model.CustomValues[4] == "false",
            "Task creation sends all four validated field values to persistence without losing decimal precision or False");
    }

    private static void Reject(Action action, string label, Action<bool, string> check)
    {
        try { action(); }
        catch (InvalidOperationException) { check(true, label); return; }
        check(false, label);
    }
    private sealed class FieldRepository : IProjectPhaseCustomFieldRepository
    {
        public List<ProjectPhaseCustomField> Fields { get; } = [];
        public Task<List<ProjectPhaseCustomField>> GetByProjectPhaseIdAsync(int id) => Task.FromResult(Fields.Where(field => field.ProjectPhaseId == id).ToList());
        public Task<ProjectPhaseCustomField?> GetByIdAsync(int id) => Task.FromResult(Fields.FirstOrDefault(field => field.Id == id));
        public Task AddAsync(ProjectPhaseCustomField field) { field.Id = Fields.Count + 1; Fields.Add(field); return Task.CompletedTask; }
        public Task UpdateAsync(ProjectPhaseCustomField field) => Task.CompletedTask;
        public Task DeleteAsync(int id) => Task.CompletedTask;
    }
    private sealed class CreationService : ITaskPhaseEntryService
    {
        public TaskCreateDto? Saved { get; private set; }
        public Task<int> CreateAsync(TaskCreateDto dto) { Saved = dto; return Task.FromResult(1); }
        public Task<TaskDetailSaveDto?> GetByIdAsync(int id) => throw new NotSupportedException();
        public Task<IEnumerable<TaskDetailSaveDto>> GetAllAsync() => throw new NotSupportedException();
    }
    private sealed class CreationNavigation : NavigationManager
    {
        public CreationNavigation() => Initialize("http://localhost/", "http://localhost/projects/1/tasks/create");
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }
}
