using System.Collections;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Repositories;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

internal static partial class WBSRowEditingChecks
{
    public static void CheckCancelledPhases(Action<bool, string> check)
    {
        var f = new Fixture();
        var draft = f.Row.Clone();
        var cancelled = draft.Phases[0];
        cancelled.TaskStatus = WBSDefaults.TASK_STATUS_CANCELLED;
        cancelled.AssigneeId = null;
        cancelled.PlanStartDate = null;
        cancelled.PlanEndDate = null;
        cancelled.ActualEndDate = new(2026, 10, 4);
        cancelled.CustomColumns![0].Value = "";
        var request = WBSRowEditing.CreateRequest(1, f.Row, draft);
        var values = request.Phases.Single().Values;
        check(values.AssigneeId == 1 && values.PlanStartDate == f.Row.Phases[0].PlanStartDate &&
              values.PlanEndDate == f.Row.Phases[0].PlanEndDate && cancelled.AssigneeId == null &&
              cancelled.PlanStartDate == null && f.Row.Phases[0].TaskStatus == 1,
            "Cancellation restores cleared mandatory values in the save payload without mutating the row or draft");
        check(WBSRowEditing.Validate(values, f.Row.Phases[0].CustomColumns!).Count == 0,
            "A cancelled phase skips required custom fields and actual-date dependencies");
        WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(f.Details[0].TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED && f.Details[0].StaffId == 1 &&
              f.Details[0].PlanStartDate == new DateTime(2026, 10, 1) &&
              f.Details[0].PlanEndDate == new DateTime(2026, 10, 5) &&
              f.Values.Single(v => v.CustomFieldId == 11).Value == "" &&
              f.Values.Single(v => v.CustomFieldId == 77).Value == "Hidden" && f.Details[1].TaskStatus == 1,
            "Backend cancellation saves empty required values while preserving mandatory columns, hidden values and other phases");
        check(WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2]).Count == 0,
            "A committed cancellation remains safe to replay");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].TaskStatus = WBSDefaults.TASK_STATUS_CANCELLED;
        request = WBSRowEditing.CreateRequest(1, f.Row, draft);
        // A direct service caller may not have used CreateRequest's fallback.
        request.Phases[0].Values.AssigneeId = 0;
        request.Phases[0].Values.PlanStartDate = null;
        request.Phases[0].Values.PlanEndDate = null;
        WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(f.Details[0].StaffId == 1 && f.Details[0].PlanStartDate == f.Row.Phases[0].PlanStartDate &&
              f.Details[0].PlanEndDate == f.Row.Phases[0].PlanEndDate,
            "Backend independently restores mandatory cancellation values from the stored phase");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].TaskStatus = WBSDefaults.TASK_STATUS_CANCELLED;
        draft.Phases[0].PlanEndDate = new(2026, 9, 30);
        draft.Phases[0].ActualStartDate = new(2026, 10, 5);
        draft.Phases[0].ActualEndDate = new(2026, 10, 1);
        draft.Phases[0].PlanManHour = -1;
        draft.Phases[0].CustomColumns![0].Value = "legacy value";
        request = WBSRowEditing.CreateRequest(1, f.Row, draft);
        check(WBSRowEditing.Validate(request.Phases[0].Values, f.Row.Phases[0].CustomColumns!).Count == 0,
            "Cancelled phases skip date ordering, hours business rules and custom type validation");
        WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(f.Values.Single(v => v.CustomFieldId == 11).Value == "legacy value" && f.Details[0].ManHours == -1,
            "Bypassing cancellation validation preserves supplied custom text without fabricating normalized values");

        var invalid = WBSRowEditing.ReadValues(draft.Phases[0]);
        foreach (var status in new[] { WBSDefaults.TASK_STATUS_NOT_STARTED, WBSDefaults.TASK_STATUS_IN_PROGRESS,
                     WBSDefaults.TASK_STATUS_COMPLETED, WBSDefaults.TASK_STATUS_ON_HOLD })
        {
            invalid.TaskStatus = status;
            check(WBSRowEditing.Validate(invalid, f.Row.Phases[0].CustomColumns!).Count >= 4,
                $"Changing a cancelled phase back to status {status} restores all its field validation");
        }

        void RejectCancellation(Action<Fixture, WBSRowUpdateRequestDTO> mutate, string name)
        {
            var fixture = new Fixture();
            var changed = fixture.Row.Clone();
            changed.Phases[0].TaskStatus = WBSDefaults.TASK_STATUS_CANCELLED;
            changed.Phases[0].CustomColumns![0].Value = "";
            changed.Phases[1].Remark = "Other phase edit";
            var update = WBSRowEditing.CreateRequest(1, fixture.Row, changed);
            mutate(fixture, update);
            var statuses = fixture.Details.Select(d => d.TaskStatus).ToArray();
            var remarks = fixture.Details.Select(d => d.Remark).ToArray();
            var custom = fixture.Values.Select(v => v.Value).ToArray();
            ExpectFailure(() => WBSRowUpdater.Apply(update, fixture.Details, fixture.Fields, fixture.Values, [1, 2], [1, 2]), name, check);
            check(statuses.SequenceEqual(fixture.Details.Select(d => d.TaskStatus)) &&
                  remarks.SequenceEqual(fixture.Details.Select(d => d.Remark)) && custom.SequenceEqual(fixture.Values.Select(v => v.Value)),
                name + " leaves the whole row unchanged");
        }
        RejectCancellation((_, r) => r.Phases[1].Values.CustomValues[22] = "bad", "An invalid active phase beside a cancellation");
        RejectCancellation((_, r) => r.Phases[0].Values.CustomValues[999] = "foreign", "Foreign custom fields on a cancelled phase");
        RejectCancellation((_, r) => r.Phases[0].Values.AssigneeId = 999, "An unavailable cancellation assignee");
        RejectCancellation((_, r) => r.Phases[0].Values.InternalReviewerId = 999, "An unavailable cancellation reviewer");
        RejectCancellation((x, _) => x.Details[0].Remark = "Concurrent change", "A stale cancelled phase");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].TaskStatus = WBSDefaults.TASK_STATUS_CANCELLED;
        draft.Phases[0].AssigneeId = 2;
        draft.Phases[0].PlanStartDate = new(2026, 10, 2);
        draft.Phases[0].PlanEndDate = new(2026, 10, 6);
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(f.Details[0].StaffId == 2 && f.Details[0].PlanStartDate == new DateTime(2026, 10, 2) &&
              f.Details[0].PlanEndDate == new DateTime(2026, 10, 6),
            "Cancellation keeps explicit valid mandatory-field edits instead of replacing them with old values");

        f = new();
        var hidden = new ProjectPhaseCustomField { Id = 33, ProjectPhaseId = 303, FieldName = "Hidden required", DataType = "String", IsRequired = true };
        f.Fields.Add(hidden);
        f.Row.Phases[2].CustomColumns = [new() { Id = 33, FieldName = hidden.FieldName, DataType = "String", IsRequired = true, Value = "" }];
        draft = f.Row.Clone();
        draft.Phases[2].TaskStatus = WBSDefaults.TASK_STATUS_CANCELLED;
        request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 303 });
        check(WBSRowEditing.Validate(request.Phases[0].Values, draft.Phases[2].CustomColumns!, true).Count == 2,
            "A new cancelled phase requires storage dates and an assignee, while hidden custom fields can be empty");
        var projectPhases = new List<ProjectPhase> { new() { Id = 303, ProjectId = 1 } };
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2], projectPhases),
            "A new cancelled phase without mandatory storage values", check);
        check(f.Details.Count == 2, "Rejected cancelled creation cannot insert a partial phase");
        draft.Phases[2].AssigneeId = 1;
        draft.Phases[2].PlanStartDate = new(2026, 10, 1);
        draft.Phases[2].PlanEndDate = new(2026, 10, 5);
        var added = WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 303 }),
            f.Details, f.Fields, f.Values, [1, 2], [1, 2], projectPhases);
        check(f.Details.Single(d => d.ProjectPhaseId == 303).TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED && added.Count == 0,
            "A new cancelled phase saves with empty hidden required custom fields once storage values are supplied");
    }
}

internal static partial class WBSFirstLoadChecks
{
    public static async Task CheckCancelledPhaseEditingAsync(Action<bool, string> check)
    {
        WBSPhaseCustomColumnDto Custom(int id, int phaseId, bool visible = true) => new()
        { Id = id, ProjectPhaseId = phaseId, FieldName = "Custom text", DataType = "String", ShowInGrid = visible, IsRequired = true, Value = "Saved value" };
        var data = new WBSGridDataDTO
        {
            Phases = [new() { PhaseId = 1, ProjectPhaseId = 101, Name = "Development", CustomColumns = [Custom(11, 101)] },
                new() { PhaseId = 2, ProjectPhaseId = 202, Name = "Testing", CustomColumns = [Custom(22, 202)] },
                new() { PhaseId = 3, ProjectPhaseId = 303, Name = "New phase", CustomColumns = [Custom(33, 303, false)] }],
            Rows = [new() { TaskId = 9, Phases = [
                new() { TaskDetialId = 501, TaskId = 9, ProjectPhaseId = 101, TaskName = "Task", AssigneeId = 1, AssigneeName = "Assignee",
                    PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 5), TaskStatus = 1, CustomColumns = [Custom(11, 101)] },
                new() { TaskDetialId = 502, TaskId = 9, ProjectPhaseId = 202, TaskName = "Task", AssigneeId = 1,
                    PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 5), TaskStatus = 1, CustomColumns = [Custom(22, 202)] },
                new() { TaskId = 9, ProjectPhaseId = 303, CustomColumns = [Custom(33, 303, false)] }
            ] }]
        };
        data.Rows[0].Phases[2].CustomColumns![0].Value = "";
        var service = new FirstLoadService(true) { ExportData = data };
        service.Projects.TrySetResult([new() { Id = 1, Name = "Selected project" }]);
        using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
            .AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(new TestTeamAuthenticationStateProvider())
            .AddSingleton<IJSRuntime, NoOpJSRuntime>().AddSingleton<NavigationManager, TestNavigationManager>()
            .AddSingleton<IWBSService>(service).BuildServiceProvider();
        await using var renderer = new FirstLoadRenderer(provider);
        var page = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderPageAsync());
        await renderer.Dispatcher.InvokeAsync(() => { });
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)typeof(TaskDetails).GetField(name, flags)!.GetValue(page)!;
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        (int? PhaseId, string Message)[] Errors() => ((IEnumerable)Field<object>("editErrors")).Cast<object>()
            .Select(error => ((int?)error.GetType().GetProperty("PhaseId")!.GetValue(error),
                (string)error.GetType().GetProperty("Message")!.GetValue(error)!)).ToArray();
        bool HasStar(int phaseId) => renderer.HasElementClass<WBSCellEditor>("wbs-required-badge", editor => editor.Phase.ProjectPhaseId == phaseId);
        async Task SetStatus(int phaseId, byte status) => await renderer.Dispatcher.InvokeAsync(() =>
            renderer.Components<RadzenDropDown<byte?>>().Single(c => c.Name == $"Edit_{phaseId}_TaskStatus").ValueChanged.InvokeAsync(status));
        var row = Field<List<WBSGridRowDTO>>("allWBSTasks").Single();
        var grid = Field<RadzenDataGrid<WBSGridRowDTO>>("wbsGrid");
        await Call("OnSelectedPhasesChanged", new[] { 1, 2, 3 });
        await Call("EditRow", row);
        check(HasStar(101) && HasStar(202), "Active phase custom fields show their required stars");
        var draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[0].CustomColumns![0].Value = "";
        draft.Phases[1].CustomColumns![0].Value = "";
        await Call("SaveRow", row);
        check(Errors().Select(e => e.PhaseId).SequenceEqual([101, 202]) && service.SavedRequests.Count == 0,
            "Required-field errors are initially separate for each active phase");
        await SetStatus(101, WBSDefaults.TASK_STATUS_CANCELLED);
        check(Errors().Single().PhaseId == 202 && !HasStar(101) && HasStar(202) && row.Phases[0].TaskStatus == 1 && service.SavedRequests.Count == 0,
            "Selecting Cancelled immediately removes only that phase's warnings and star without saving");
        await SetStatus(101, WBSDefaults.TASK_STATUS_IN_PROGRESS);
        await Call("SaveRow", row);
        check(HasStar(101) && HasStar(202) && Errors().Length == 2 && service.SavedRequests.Count == 0,
            "Returning to an active status restores stars and required-field validation");
        await SetStatus(101, WBSDefaults.TASK_STATUS_CANCELLED);
        draft.Phases[1].CustomColumns![0].Value = "Ready";
        draft.Phases[0].AssigneeId = null;
        draft.Phases[0].PlanStartDate = null;
        draft.Phases[0].PlanEndDate = null;
        service.FailSave = true;
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 1 && grid.IsRowInEditMode(row) && row.Phases[0].TaskStatus == 1 &&
              draft.Phases[0].PlanStartDate == null && !HasStar(101) && HasStar(202),
            "A failed cancellation save preserves the draft and leaves the displayed record unchanged");
        await Call("CancelEdit", row);
        check(row.Phases[0].TaskStatus == 1 && row.Phases[0].AssigneeId == 1 && row.Phases[0].CustomColumns![0].Value == "Saved value",
            "The row Cancel button discards cancellation and field clearing together");
        service.FailSave = false;
        service.FailGridLoad = true;
        await Call("EditRow", row);
        draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[0].CustomColumns![0].Value = "";
        draft.Phases[0].AssigneeId = null;
        draft.Phases[0].PlanStartDate = null;
        draft.Phases[0].PlanEndDate = null;
        await SetStatus(101, WBSDefaults.TASK_STATUS_CANCELLED);
        await Call("SaveRow", row);
        check(!grid.IsRowInEditMode(row) && row.Phases[0].TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED &&
              row.Phases[0].AssigneeId == 1 && row.Phases[0].AssigneeName == "Assignee" &&
              row.Phases[0].PlanStartDate == new DateTime(2026, 10, 1) && row.Phases[0].PlanEndDate == new DateTime(2026, 10, 5) &&
              row.Phases[0].CustomColumns![0].Value == "" && row.Phases[1].TaskStatus == 1,
            "Committed cancellation displays restored mandatory values even when the subsequent grid refresh fails");
        check(Field<WBSProgressSummaryDTO>("progressSummary").Phases[0].Counts.Cancelled == 1,
            "Cancellation updates the saved phase progress summary");
        await Call("EditRow", row);
        await SetStatus(101, WBSDefaults.TASK_STATUS_IN_PROGRESS);
        var saves = service.SavedRequests.Count;
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == saves && Errors().Single().PhaseId == 101 && HasStar(101) && HasStar(202),
            "Reactivating a saved cancelled phase requires its previously empty custom fields");
        await Call("CancelEdit", row);
        await Call("AddPhase", row, 2);
        check(renderer.TextContent().Contains("Required") && HasStar(303) && !HasStar(101) && HasStar(202),
            "A new active phase shows both its hidden-field required label and star");
        await SetStatus(303, WBSDefaults.TASK_STATUS_CANCELLED);
        check(!renderer.TextContent().Contains("Required") && !HasStar(303) && !HasStar(101) && HasStar(202),
            "A new cancelled phase hides hidden-field required labels and stars");
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == saves && Errors().Length == 2 && Errors().All(e => e.PhaseId == 303),
            "New cancelled phases still need planned dates and an assignee because no saved values exist");
        draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[2].AssigneeId = 1;
        draft.Phases[2].PlanStartDate = new(2026, 10, 1);
        draft.Phases[2].PlanEndDate = new(2026, 10, 5);
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == saves + 1 && !grid.IsRowInEditMode(row) && row.Phases[2].HasTaskDetail &&
              service.SavedRequests.Last().Phases.Single().Values.CustomValues[33] == "" &&
              row.Phases[2].TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED && data.Phases.All(p => p.CustomColumns.All(f => f.IsRequired)),
            "A new cancelled phase can save empty hidden required fields without changing their IsRequired configuration");
    }
}
