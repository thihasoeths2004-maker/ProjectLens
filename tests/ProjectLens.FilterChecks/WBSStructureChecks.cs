using System.Reflection;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;

internal static class WBSStructureChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var buildRows = typeof(WBSRepository).GetMethod("BuildGridRows", BindingFlags.Static | BindingFlags.NonPublic)!;
        List<WBSPhaseDTO> phases =
        [
            new()
            {
                PhaseId = 1, ProjectPhaseId = 101, Name = "Development",
                CustomColumns =
                [
                    new() { Id = 41, ProjectPhaseId = 101, FieldName = "Hours", DataType = "Decimal", ShowInGrid = true }
                ]
            },
            new()
            {
                PhaseId = 2, ProjectPhaseId = 202, Name = "Testing",
                CustomColumns =
                [
                    new() { Id = 42, ProjectPhaseId = 202, FieldName = "Hours", DataType = "Integer", ShowInGrid = true }
                ]
            }
        ];
        List<TaskDetail> details =
        [
            new()
            {
                Id = 501, TaskId = 9, ProjectPhaseId = 202, Task = new() { Id = 9, Name = "Second task" },
                StaffId = 7, Staff = new() { Id = 7, Name = "Assignee", PhotoUrl = "staff.png" },
                InternalReviewerId = 8, ManHours = 2.5m, ActualManHours = 3.75m, TaskStatus = 2,
                PlanStartDate = new(2026, 10, 2), PlanEndDate = new(2026, 10, 3), Remark = "existing"
            },
            new() { Id = 502, TaskId = 3, ProjectPhaseId = 101, Task = new() { Id = 3, Name = "First task" } }
        ];
        List<Staff> reviewers = [new() { Id = 8, Name = "Reviewer", PhotoUrl = "reviewer.png" }];
        List<TaskCustomValue> values =
        [
            new() { TaskId = 9, CustomFieldId = 42, Value = "12" },
            new() { TaskId = 3, CustomFieldId = 41, Value = "1.5" }
        ];

        List<WBSGridRowDTO> Build(List<WBSPhaseDTO> sourcePhases, List<TaskDetail> sourceDetails, List<TaskCustomValue> sourceValues) =>
            (List<WBSGridRowDTO>)buildRows.Invoke(null, [sourcePhases, sourceDetails, reviewers, sourceValues])!;

        void Rejects(Action action, string name)
        {
            try
            {
                action();
            }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
            {
                check(true, name);
                return;
            }
            check(false, name);
        }

        var rows = Build(phases, details, values);
        check(rows.Select(row => row.TaskId).SequenceEqual([3, 9]), "Task order is deterministic for paging");
        check(rows.All(row => row.Phases.Select(p => p.ProjectPhaseId).SequenceEqual([101, 202])),
            "Every row uses the metadata's phase order");

        var empty = rows[1].Phases[0];
        check(empty.TaskId == 9 && empty.ProjectPhaseId == 101 && empty.ProjectPhaseMasterId == 1 && !empty.HasTaskDetail,
            "Missing phase details retain task and phase identities");
        check(empty.TaskDetialId == null && empty.TaskStatus == null && empty.PlanStartDate == null,
            "A missing phase is not displayed as an existing not-started detail");
        check(empty.CustomColumns!.Single().Id == 41 && empty.CustomColumns!.Single().Value == "",
            "Missing phase details still carry their custom field definitions");

        var existing = rows[1].Phases[1];
        check(existing.HasTaskDetail && existing.TaskDetialId == 501 && existing.PlanManHour == 2.5m && existing.ActualManHour == 3.75m && existing.TaskStatus == 2,
            "Existing details are matched by project-phase ID");
        check(existing.AssigneeName == "Assignee" && existing.AssigneePhoto == "staff.png" &&
              existing.InternalReviewerName == "Reviewer" && existing.InternalReviewerPhoto == "reviewer.png" &&
              existing.PlanStartDate == new DateTime(2026, 10, 2) && existing.Remark == "existing",
            "Existing display data survives the new mapping");
        check(existing.CustomColumns!.Single().Value == "12" && rows[0].Phases[0].CustomColumns!.Single().Value == "1.5",
            "Custom values are isolated by task and custom field IDs");

        empty.CustomColumns!.Single().Value = "edited";
        check(phases[0].CustomColumns.Single().Value == "" && rows[0].Phases[0].CustomColumns!.Single().Value == "1.5",
            "Row custom values do not share mutable objects with metadata or other tasks");
        check(Build(phases, [], []).Count == 0 && phases[1].CustomColumns.Count == 1,
            "Phase metadata remains available without tasks");

        Rejects(() => Build([phases[0], new() { PhaseId = 1, ProjectPhaseId = 303 }], details, values),
            "Duplicate project phases are reported instead of collapsed");
        Rejects(() => Build([new() { PhaseId = 1 }], details, values),
            "Project phase mapping requires an actual project-phase ID");
        Rejects(() => Build(phases, [new() { Id = 504, TaskId = 9, ProjectPhaseId = 999 }], values),
            "Task details cannot silently fall outside the loaded phase metadata");
        Rejects(() => Build(phases, [.. details, new() { Id = 503, TaskId = 9, ProjectPhaseId = 202 }], values),
            "Duplicate task details are reported instead of selecting the first");
        Rejects(() => Build(phases, details, [.. values, new() { TaskId = 9, CustomFieldId = 42, Value = "99" }]),
            "Duplicate custom values are reported instead of selecting the first");

        List<GridColumn> columns = [];
        WBSDefaults.AddCustomColumns(
        [
            new() { Id = 51, FieldName = "TaskName", DataType = "String", ShowInGrid = true },
            new() { Id = 52, FieldName = "TaskName", DataType = "String", ShowInGrid = true }
        ], columns);
        var sameNames = new WBSTaskDetailDTO
        {
            CustomColumns = [new() { Id = 52, FieldName = "TaskName", Value = "second" }, new() { Id = 51, FieldName = "TaskName", Value = "first" }]
        };
        check(columns.Select(c => c.Property).Distinct().Count() == 2 && columns.All(c => c.Title == "TaskName"),
            "Duplicate custom labels have distinct grid keys");
        check((string?)columns[0].Selector(sameNames) == "first" && (string?)columns[1].Selector(sameNames) == "second",
            "Custom cell selectors resolve field IDs rather than labels");
        check(columns[1].Clone().CustomFieldId == 52, "Cloning a grid column preserves custom field identity");

        using var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Integrated Security=True;TrustServerCertificate=True").Options);
        check(context.Model.FindEntityType(typeof(WBSPhaseDTO)) == null &&
              context.Model.FindEntityType(typeof(WBSGridDataDTO)) == null &&
              context.Model.FindEntityType(typeof(GridColumn)) == null,
            "DTO and grid metadata additions are not mapped database entities");

        // Exercise LoadData with a service response, without a database or renderer.
        await using var page = new TaskDetails();
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        var pageType = typeof(TaskDetails);
        var statusColumn = WBSDefaults.WBSColumns.Single(c => c.Property == "TaskStatus");
        var statusFragment = (Microsoft.AspNetCore.Components.RenderFragment)pageType
            .GetMethod("FormatStatusColumn", instance)!.Invoke(page, [statusColumn, empty])!;
        using var statusBuilder = new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder();
        statusFragment(statusBuilder);
        check(statusBuilder.GetFrames().Count == 0, "Missing phase details render a blank status cell");
        var service = new GridDataService { Data = new() { Phases = phases, Rows = Build(phases, details, values) } };
        pageType.GetProperty("IWBSService", instance)!.SetValue(page, service);
        pageType.GetField("projectId", instance)!.SetValue(page, 1);
        pageType.GetField("selectedPhases", instance)!.SetValue(page, new[] { 2 });
        phases[0].CustomColumns.Add(new() { Id = 43, ProjectPhaseId = 101, FieldName = "Hidden", ShowInGrid = false });
        var loadData = pageType.GetMethod("LoadData", instance)!;
        await (Task)loadData.Invoke(page, [new LoadDataArgs { Skip = 0, Top = 1 }])!;
        var pageRows = (List<WBSGridRowDTO>)pageType.GetField("allWBSTasks", instance)!.GetValue(page)!;
        check(pageRows.Count == 1 && pageRows[0].TaskId == 3 &&
              (int)pageType.GetField("count", instance)!.GetValue(page)! == 2,
            "Grid load uses the combined metadata response and preserves paging");
        check(!phases[0].Status && phases[1].Status,
            "Refreshing phase metadata preserves the selected phase visibility");
        var pageColumns = (List<(GridColumn Column, int PhaseIndex)>)pageType.GetField("cachedPhaseColumns", instance)!.GetValue(page)!;
        check(pageColumns.Any(c => c.Column.CustomFieldId == 42 && c.PhaseIndex == 1) &&
              pageColumns.All(c => c.Column.CustomFieldId != 43),
            "Phase definitions supply columns and respect ShowInGrid independently of rows");

        var filters = (Dictionary<string, string>)pageType.GetField("columnFilters", instance)!.GetValue(page)!;
        filters["CustomField_42_1_from"] = "13";
        await (Task)loadData.Invoke(page, [new LoadDataArgs { Skip = 0, Top = 10 }])!;
        check(((List<WBSGridRowDTO>)pageType.GetField("allWBSTasks", instance)!.GetValue(page)!).Count == 0 &&
              (int)pageType.GetField("countMain", instance)!.GetValue(page)! == 2 &&
              ((List<(GridColumn Column, int PhaseIndex)>)pageType.GetField("cachedPhaseColumns", instance)!.GetValue(page)!)
                  .Any(c => c.Column.CustomFieldId == 42),
            "Filtering to zero rows retains the custom column schema and unfiltered task count");

        filters.Clear();
        service.Data = new() { Phases = phases };
        await (Task)loadData.Invoke(page, [new LoadDataArgs { Skip = 0, Top = 10 }])!;
        check((int)pageType.GetField("countMain", instance)!.GetValue(page)! == 0 &&
              ((List<(GridColumn Column, int PhaseIndex)>)pageType.GetField("cachedPhaseColumns", instance)!.GetValue(page)!)
                  .Any(c => c.Column.CustomFieldId == 42),
            "Projects without task rows still load independent phase column metadata");
    }

    private sealed class GridDataService : IWBSService
    {
        public Task<bool> RemoveWBSRowAsync(int projectId, int taskId) => throw new NotSupportedException();
        public Task<List<WBSStaffOptionDTO>> GetWBSStaffOptionsAsync() => throw new NotSupportedException();
        public Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request) => throw new NotSupportedException();
        public WBSGridDataDTO Data { get; set; } = new();
        public Task<WBSGridDataDTO> GetWBSGridDataAsync(int projectId) => Task.FromResult(Data);
        public Task<List<WBSGridRowDTO>> GetAllWBSTaskDetialAsync(int projectId) => throw new NotSupportedException();
        public Task<List<WBSPhaseDTO>> GetWBSPhasesByProjectIDAsync(int projectId) => throw new NotSupportedException();
        public Task<List<WBSPhaseDTO>> GetAllWBSPhasesAsync() => throw new NotSupportedException();
        public Task<int> GetDistinctTaskCountByProjectAsync(int projectId) => throw new NotSupportedException();
        public Task<List<CodePhaseDTO>> GetAllCodePhaseTaskDetailsAsync(int projectId) => throw new NotSupportedException();
        public Task<List<UTCreationPhaseDTO>> GetAllUTCreationPhaseTaskDetailsAsync(int projectId) => throw new NotSupportedException();
        public Task<List<ProjectResponseDto>> GetActiveProjectsByTeamAsync(int teamId) => throw new NotSupportedException();
    }
}
