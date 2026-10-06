using System.Reflection;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

// A small interactive renderer exercises the actual page and Radzen first-render
// lifecycle. RenderTree APIs are intentionally confined to this test harness.
#pragma warning disable BL0006
internal static partial class WBSFirstLoadChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        await CheckTeamProjectsAsync(check);
        foreach (var hasRows in new[] { true, false })
        {
            var service = new FirstLoadService(hasRows);
            using var provider = new ServiceCollection()
                .AddLogging()
                .AddRadzenComponents()
                .AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(new TestTeamAuthenticationStateProvider())
                .AddSingleton<IJSRuntime, NoOpJSRuntime>()
                .AddSingleton<NavigationManager, TestNavigationManager>()
                .AddSingleton<IWBSService>(service)
                .BuildServiceProvider();
            await using var renderer = new FirstLoadRenderer(provider);

            // Hold project initialization open to expose premature grid requests.
            var renderTask = renderer.Dispatcher.InvokeAsync(() => renderer.RenderPageAsync());
            await service.ProjectRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            check(service.GridRequests.Count == 0, "Grid waits for project initialization before its first request");
            service.Projects.TrySetResult([new() { Id = 1, Name = "Selected project", TeamId = 1 },
                new() { Id = 2, Name = "Other team project", TeamId = 1 }]);
            var page = await renderTask.WaitAsync(TimeSpan.FromSeconds(10));
            await renderer.Dispatcher.InvokeAsync(() => { });

            check(service.GridRequests.SequenceEqual([1]),
                hasRows ? "First render automatically loads the selected project once" : "First render loads an empty project once");
            const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
            var rows = (List<WBSGridRowDTO>?)typeof(TaskDetails).GetField("allWBSTasks", instance)!.GetValue(page);
            check(rows != null && rows.Count == (hasRows ? 1 : 0),
                hasRows ? "Selected project rows are available without pressing Refresh" : "An empty result is marked loaded without repeated requests");
            check(!(bool)typeof(TaskDetails).GetField("isPageLoading", instance)!.GetValue(page)! &&
                  !(bool)typeof(TaskDetails).GetField("isLoading", instance)!.GetValue(page)!,
                "Initial loading indicators finish after the first request");
            if (hasRows)
            {
                await CheckEditingAsync(renderer, page, service, rows![0], provider.GetRequiredService<IJSRuntime>() as NoOpJSRuntime ?? throw new InvalidOperationException(), check);
                await CheckPhaseRemovalAsync(renderer, page, service, check);
                await CheckFilteredExportAsync(renderer, page, service, provider.GetRequiredService<IJSRuntime>() as NoOpJSRuntime ?? throw new InvalidOperationException(), check);
                await CheckRemovalAsync(renderer, page, service, provider.GetRequiredService<DialogService>(), check);
            }
        }
        await CheckProgressAsync(check);
        await CheckCancelledPhaseEditingAsync(check);
        await CheckCustomTypesAsync(check);
        await CheckAssigneeOptionsAsync(check);
    }

    private static async Task CheckPhaseRemovalAsync(FirstLoadRenderer renderer, TaskDetails page, FirstLoadService service,
        Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)(typeof(TaskDetails).GetField(name, flags)?.GetValue(page)
            ?? typeof(TaskDetails).GetProperty(name, flags)!.GetValue(page))!;
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        bool Label(RadzenButton button, string label) => button.Attributes != null && button.Attributes.TryGetValue("aria-label", out var value) &&
            Equals(value, label);
        var grid = Field<RadzenDataGrid<WBSGridRowDTO>>("wbsGrid");
        var notifications = renderer.ServicesForChecks.GetRequiredService<NotificationService>();
        service.ExportData = null;
        await Call("ClearAllFiltersClick");
        await Call("RefreshClick");
        await Call("OnSelectedPhasesChanged", new[] { 1, 2 });
        var row = Field<List<WBSGridRowDTO>>("allWBSTasks").Single();
        var savedCount = service.SavedRequests.Count;
        check(row.Phases.All(p => p.HasTaskDetail) &&
            renderer.Components<RadzenButton>().Count(b => Label(b, "Remove phase") && b.Icon == "layers_clear" &&
                b.ButtonStyle == ButtonStyle.Warning && b.MouseEnter.HasDelegate) == 2 &&
            renderer.Components<RadzenButton>().Any(b => Label(b, "Remove task") && b.Icon == "delete_outline" && b.MouseEnter.HasDelegate),
            "Phase removal uses an accessible layers icon distinct from the task trash icon, with Radzen hover tooltips");

        await Call("OnSelectedPhasesChanged", new[] { 2 });
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var removeButton = renderer.Components<RadzenButton>().Single(b => Label(b, "Remove phase"));
            await removeButton.MouseEnter.InvokeAsync(default(ElementReference));
            await removeButton.Click.InvokeAsync(new MouseEventArgs());
        });
        var draft = Field<WBSGridRowDTO>("editDraft");
        check(grid.IsRowInEditMode(row) && Field<HashSet<int>>("removedPhaseIds").SetEquals([202]) &&
            row.Phases[1].HasTaskDetail && draft.Phases[1].HasTaskDetail && service.SavedRequests.Count == savedCount,
            "Remove phase starts editing and stages deletion without changing the displayed record or writing to the service");
        check(Field<int>("RemainingPhaseCount") == 1 && Field<IEnumerable<int>>("selectedPhases").SequenceEqual([2]),
            "Last-phase protection counts saved phases outside the selected grid columns");
        check(renderer.TextContent().Contains("Remove on Save") && renderer.Components<WBSCellEditor>().All(e => e.Phase.ProjectPhaseId != 202) &&
            renderer.Components<RadzenButton>().Any(b => Label(b, "Undo phase removal") && b.Icon == "undo" && b.MouseEnter.HasDelegate),
            "A staged deletion replaces its editors with read-only cells and an accessible Undo action");
        await Call("RemovePhase", row, 1);
        await Call("RemovePhase", new WBSGridRowDTO { TaskId = 100 }, 1);
        check(Field<HashSet<int>>("removedPhaseIds").SetEquals([202]) && ReferenceEquals(Field<WBSGridRowDTO>("editDraft"), draft),
            "Repeated removal and a different row cannot replace or duplicate the staged phase deletion");
        await Call("UndoRemovePhase", row, 1);
        draft.Phases[1].Remark = "Draft before deletion";
        await Call("RemovePhase", row, 1);
        await Call("UndoRemovePhase", row, 1);
        check(Field<HashSet<int>>("removedPhaseIds").Count == 0 && draft.Phases[1].Remark == "Draft before deletion" &&
            renderer.Components<WBSCellEditor>().Any(e => e.Phase.ProjectPhaseId == 202),
            "Undo restores phase editing and preserves values entered before the deletion was staged");
        await Call("RemovePhase", row, 1);
        await Call("CancelEdit", row);
        check(!grid.IsRowInEditMode(row) && Field<HashSet<int>>("removedPhaseIds").Count == 0 &&
            row.Phases[1].HasTaskDetail && row.Phases[1].Remark == "Later update" && service.SavedRequests.Count == savedCount,
            "Cancel discards a staged phase deletion and its draft edits without a database request");

        await Call("OnSelectedPhasesChanged", new[] { 1, 2 });
        await Call("RemovePhase", row, 1);
        draft = Field<WBSGridRowDTO>("editDraft");
        // Invalid draft values in a deleted phase must not prevent saving its removal.
        draft.Phases[1].PlanStartDate = null;
        draft.Phases[1].AssigneeId = null;
        draft.Phases[1].CustomColumns!.Single(f => f.Id == 31).Value = "";
        draft.Phases[0].Remark = "Retained phase edit";
        service.FailSave = true;
        await Call("SaveRow", row);
        check(grid.IsRowInEditMode(row) && Field<HashSet<int>>("removedPhaseIds").SetEquals([202]) &&
            ReferenceEquals(Field<WBSGridRowDTO>("editDraft"), draft) && row.Phases[1].HasTaskDetail &&
            service.SavedRequests.Count == savedCount + 1,
            "Removed phases bypass field validation while a failed mixed save retains deletion and edits for retry");
        var removal = service.SavedRequests.Last().Phases.Single(p => p.ProjectPhaseId == 202);
        check(removal.IsRemoved && !removal.IsNew && removal.TaskDetailId == 1102 &&
            removal.Original.CustomValues.Keys.Order().SequenceEqual([31, 32, 33]) &&
            removal.Original.CustomValues[31] == "Required value",
            "A saved-phase deletion carries its persisted identity and original visible and hidden custom values");
        service.FailSave = false;
        service.SaveWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.SaveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var saving = Call("SaveRow", row);
        await service.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Call("SaveRow", row);
        await Call("UndoRemovePhase", row, 1);
        await Call("RemovePhase", row, 0);
        await Call("CancelEdit", row);
        check(Field<bool>("isSavingRow") && Field<HashSet<int>>("removedPhaseIds").SetEquals([202]) &&
            service.SavedRequests.Count == savedCount + 2,
            "A phase-removal save cannot be duplicated, undone, cancelled, or extended while it is in progress");
        service.SaveWait.TrySetResult(true);
        await saving.WaitAsync(TimeSpan.FromSeconds(10));
        service.SaveWait = null;
        check(!grid.IsRowInEditMode(row) && Field<HashSet<int>>("removedPhaseIds").Count == 0 &&
            !row.Phases[1].HasTaskDetail && row.Phases[1].TaskId == row.TaskId && row.Phases[1].ProjectPhaseId == 202 &&
            row.Phases[1].ProjectPhaseMasterId == 2 && row.Phases[1].CustomColumns!.All(f => f.Value == "") &&
            row.Phases[0].Remark == "Retained phase edit" && Field<int>("countMain") == 1 &&
            renderer.Components<RadzenButton>().Any(b => b.Text == "Add phase"),
            "Successful mixed save keeps the task and phase metadata, clears every removed value, and restores Add phase");

        savedCount = service.SavedRequests.Count;
        await Call("RemovePhase", row, 0);
        check(Field<HashSet<int>>("removedPhaseIds").Count == 0 && row.Phases[0].HasTaskDetail &&
            service.SavedRequests.Count == savedCount && notifications.Messages.Last().Summary == "Keep one phase",
            "Removing the last persisted phase is blocked until a replacement is staged");
        await Call("AddPhase", row, 1);
        draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[1].AssigneeId = 2;
        draft.Phases[1].PlanStartDate = new(2026, 10, 2);
        draft.Phases[1].PlanEndDate = new(2026, 10, 5);
        draft.Phases[1].CustomColumns!.Single(f => f.Id == 31).Value = "Replacement required";
        await Call("RemovePhase", row, 0);
        await Call("RemoveNewPhase", row, 1);
        check(Field<HashSet<int>>("removedPhaseIds").SetEquals([101]) && Field<HashSet<int>>("newPhaseIds").SetEquals([202]) &&
            notifications.Messages.Last().Summary == "Keep one phase",
            "Removing an unsaved replacement is blocked when it would leave the task with no phase");
        await Call("CancelEdit", row);
        check(row.Phases[0].HasTaskDetail && !row.Phases[1].HasTaskDetail &&
            Field<HashSet<int>>("removedPhaseIds").Count == 0 && Field<HashSet<int>>("newPhaseIds").Count == 0 &&
            service.SavedRequests.Count == savedCount,
            "Cancel discards a replacement and a last-phase deletion together");

        // Also defend Save against stale or forged client state that bypassed the staging guard.
        await Call("EditRow", row);
        Field<HashSet<int>>("removedPhaseIds").Add(101);
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == savedCount && grid.IsRowInEditMode(row),
            "Save independently rejects an edit state that would remove every project phase");
        await Call("CancelEdit", row);

        await Call("AddPhase", row, 1);
        draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[1].AssigneeId = 2;
        draft.Phases[1].PlanStartDate = new(2026, 10, 2);
        draft.Phases[1].PlanEndDate = new(2026, 10, 5);
        draft.Phases[1].CustomColumns!.Single(f => f.Id == 31).Value = "Replacement required";
        await Call("RemovePhase", row, 0);
        await Call("SaveRow", row);
        var replacement = service.SavedRequests.Last();
        check(replacement.Phases.Count == 2 && replacement.Phases.Single(p => p.ProjectPhaseId == 101).IsRemoved &&
            replacement.Phases.Single(p => p.ProjectPhaseId == 202).IsNew && !row.Phases[0].HasTaskDetail &&
            row.Phases[1].HasTaskDetail && row.Phases[1].TaskName == "Loaded task" && Field<int>("countMain") == 1,
            "The same Save can remove the final existing phase and add its valid replacement without losing the task");
    }

    private static async Task CheckRemovalAsync(FirstLoadRenderer renderer, TaskDetails page, FirstLoadService service,
        DialogService dialogs, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)(typeof(TaskDetails).GetField(name, flags)?.GetValue(page)
            ?? typeof(TaskDetails).GetProperty(name, flags)!.GetValue(page))!;
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, args);
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        var notifications = renderer.ServicesForChecks.GetRequiredService<NotificationService>();
        var grid = Field<RadzenDataGrid<WBSGridRowDTO>>("wbsGrid");
        service.ExportData = null;
        await Call("ClearAllFiltersClick");
        await Call("OnSelectedPhasesChanged", new[] { 1 });
        var row = Field<List<WBSGridRowDTO>>("allWBSTasks").Single();
        var requested = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogCount = 0;
        dialogs.OnOpen += (title, _, _, _) => { dialogCount++; requested.TrySetResult(title); };
        async Task Confirm(bool answer) => await renderer.Dispatcher.InvokeAsync(() => dialogs.Close(answer));
        check(renderer.Components<RadzenButton>().Any(b => b.Attributes?.TryGetValue("aria-label", out var label) == true &&
            Equals(label, "Remove task") && b.Icon == "delete_outline" && !b.Disabled && b.ButtonStyle == ButtonStyle.Danger) &&
            grid.ColumnsCollection.Single(c => c.Title == "Actions").Width == "80px",
            "Remove renders beside Edit in the compact frozen Actions column");
        await Call("EditRow", row);
        await Call("RemoveRow", row);
        check(dialogCount == 0 && service.RemovalRequests.Count == 0, "Remove cannot discard an unsaved edit draft");
        await Call("CancelEdit", row);

        var removing = Call("RemoveRow", row);
        check(await requested.Task.WaitAsync(TimeSpan.FromSeconds(10)) == "Remove task", "Remove opens the Radzen confirmation dialog");
        var gridRequests = service.GridRequests.Count;
        await Call("RemoveRow", row);
        await Call("EditRow", row);
        await Call("RefreshClick");
        await Call("HandleProjectChanged", 2);
        await Call("OnSelectedPhasesChanged", new[] { 2 });
        await Call("LoadData", new LoadDataArgs { Skip = 10, Top = 10 });
        await Call("ExportClick", new RadzenSplitButtonItem { Value = "xlsx" });
        check(Field<bool>("IsRemovingRow") && !Field<bool>("HasPendingEdit") &&
            !grid.AllowPaging && !grid.AllowSorting && !grid.AllowFiltering && dialogCount == 1 &&
            Field<int>("projectId") == 1 && Field<IEnumerable<int>>("selectedPhases").SequenceEqual([1]) &&
            service.GridRequests.Count == gridRequests && !grid.IsRowInEditMode(row),
            "Confirmation guards duplicate removal, editing, exporting, project changes, and grid reloads");
        await Confirm(false);
        await removing;
        check(service.RemovalRequests.Count == 0 && Field<List<WBSGridRowDTO>>("allWBSTasks").Contains(row) &&
            !Field<bool>("IsRemovingRow") && grid.AllowPaging,
            "Cancelling removal keeps the task and releases the grid controls");

        requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.FailRemoval = true;
        removing = Call("RemoveRow", row);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Confirm(true);
        await removing;
        check(Field<List<WBSGridRowDTO>>("allWBSTasks").Contains(row) && Field<int>("countMain") == 1 &&
            notifications.Messages.Last().Summary == "Removal failed" && !Field<bool>("IsRemovingRow"),
            "A failed deletion leaves displayed records and counts unchanged and permits retry");

        service.FailRemoval = false;
        service.RemovalWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        service.RemovalStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        removing = Call("RemoveRow", row);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Confirm(true);
        await service.RemovalStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Call("RemoveRow", row);
        check(service.RemovalRequests.Count == 2 && Field<bool>("IsRemovingRow") &&
            service.RemovalRequests.Last() == (1, 9), "Confirmed removal stays busy and sends stable project/task IDs once");
        service.RemovalWait.TrySetResult(true);
        await removing;
        check(Field<List<WBSGridRowDTO>>("allWBSTasks").Count == 0 && Field<int>("countMain") == 0 &&
            !Field<bool>("IsRemovingRow") && grid.AllowPaging && notifications.Messages.Last().Summary == "Task removed",
            "Removing the final task reloads an empty grid and updates the project count");

        service.RemovalWait = null;
        service.ExportData = WBSExcelExportChecks.Fixture();
        for (var id = 3; id <= 11; id++)
        {
            var added = service.ExportData.Rows[0].Clone();
            added.TaskId = id;
            added.Phases.ForEach(p => { p.TaskId = id; p.TaskName = $"Task {id}"; });
            service.ExportData.Rows.Add(added);
        }
        await Call("RefreshClick");
        await renderer.Dispatcher.InvokeAsync(() => grid.GoToPage(1, true));
        row = Field<List<WBSGridRowDTO>>("allWBSTasks").Single();
        requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        removing = Call("RemoveRow", row);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Confirm(true);
        await removing;
        check(grid.CurrentPage == 0 && Field<int>("currentSkip") == 0 && Field<int>("countMain") == 10 &&
            Field<List<WBSGridRowDTO>>("allWBSTasks").Count == 10,
            "Deleting the last row on the final page moves to the preceding page");

        row = Field<List<WBSGridRowDTO>>("allWBSTasks").First();
        service.ExportData.Rows.RemoveAll(r => r.TaskId == row.TaskId);
        requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        removing = Call("RemoveRow", row);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Confirm(true);
        await removing;
        check(!Field<List<WBSGridRowDTO>>("allWBSTasks").Any(r => r.TaskId == row.TaskId) &&
            notifications.Messages.Last().Summary == "Task no longer available", "Already-removed rows refresh without claiming a new deletion");

        row = Field<List<WBSGridRowDTO>>("allWBSTasks").First();
        service.FailGridLoad = true;
        requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        removing = Call("RemoveRow", row);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Confirm(true);
        await removing;
        check(!Field<List<WBSGridRowDTO>>("allWBSTasks").Contains(row) &&
            notifications.Messages.Last().Summary == "Task removed; refresh failed" && !Field<bool>("IsRemovingRow"),
            "A post-commit refresh failure keeps the removed row hidden and reports the committed result clearly");
        check(typeof(TaskDetails).GetField("filteredExportRows", flags)!.GetValue(page) == null,
            "Committed task removal invalidates filtered export even when its refresh fails");
        service.FailGridLoad = false;
    }

    private static async Task CheckEditingAsync(FirstLoadRenderer renderer, TaskDetails page, FirstLoadService service,
        WBSGridRowDTO row, NoOpJSRuntime js, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)typeof(TaskDetails).GetField(name, flags)!.GetValue(page)!;
        List<string> Errors() => Field<IEnumerable<object>>("editErrors")
            .Select(error => (string)error.GetType().GetProperty("Message")!.GetValue(error)!).ToList();
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        var grid = Field<RadzenDataGrid<WBSGridRowDTO>>("wbsGrid");
        var actions = grid.ColumnsCollection.Single(c => c.Title == "Actions");
        check(grid.EditMode == DataGridEditMode.Single && actions.Frozen && actions.FrozenPosition == FrozenColumnPosition.Right &&
              ReferenceEquals(grid.ColumnsCollection.Last(), actions) &&
              !actions.Filterable && !actions.Sortable && !actions.Resizable && string.IsNullOrEmpty(actions.Property),
            "Actions column is last and frozen on the right, and the grid edits one row at a time");
        await Call("OnSelectedPhasesChanged", new[] { 1, 2 });
        service.NextGridLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Call("OnColumnFilterChanged", "Remark_0", "");
        await Call("EditRow", row);
        check(!grid.IsRowInEditMode(row), "Editing waits for a pending filter refresh instead of discarding it");
        await service.NextGridLoad.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await renderer.Dispatcher.InvokeAsync(() => { });
        await Call("EditRow", row);
        check(grid.IsRowInEditMode(row) && !grid.AllowSorting && !grid.AllowFiltering && !grid.AllowPaging,
            "Entering edit mode protects paging, sorting, and filtering");
        check(renderer.Components<WBSCellEditor>().Count == 15 && renderer.Components<WBSCellEditor>().All(e => e.Phase.HasTaskDetail && e.Column.Property != "TaskName"),
            "Only editable existing phase cells render editors; names, photos, and missing phases stay read-only");
        var draft = Field<WBSGridRowDTO>("editDraft");
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.Components<RadzenNumeric<decimal?>>().Single(c => c.Name == "Edit_101_CustomField_23").ValueChanged.InvokeAsync(6);
            await renderer.Components<RadzenTextBox>().Single(c => c.Name == "Edit_101_CustomField_22").ValueChanged.InvokeAsync("Changed custom text");
            await renderer.Components<RadzenDatePicker<DateTime?>>().Single(c => c.Name == "Edit_101_CustomField_26").ValueChanged.InvokeAsync(new DateTime(2026, 10, 2, 10, 30, 0));
            await renderer.Components<RadzenDropDown<int?>>().Single(c => c.Name == "Edit_101_AssigneeName").ValueChanged.InvokeAsync(2);
        });
        check(draft.Phases[0].CustomColumns!.Single(c => c.Id == 23).Value == "6" &&
              draft.Phases[0].CustomColumns!.Single(c => c.Id == 26).Value!.StartsWith("2026-10-02T10:30:00") && draft.Phases[0].AssigneeId == 2 &&
              row.Phases[0].AssigneeId == 1 && row.Phases[0].CustomColumns!.Single(c => c.Id == 23).Value == "5",
            "Rendered staff, numeric, date, and text editors write only to the draft");
        async Task SetStatus(byte? status) => await renderer.Dispatcher.InvokeAsync(() =>
            renderer.Components<RadzenDropDown<byte?>>().Single(c => c.Name == "Edit_101_TaskStatus").ValueChanged.InvokeAsync(status));
        async Task SetActualDate(string property, DateTime? value) => await renderer.Dispatcher.InvokeAsync(() =>
            renderer.Components<RadzenDatePicker<DateTime?>>().Single(c => c.Name == $"Edit_101_{property}").ValueChanged.InvokeAsync(value));
        async Task SetHours(string property, decimal? value) => await renderer.Dispatcher.InvokeAsync(() =>
            renderer.Components<RadzenNumeric<decimal?>>().Single(c => c.Name == $"Edit_101_{property}").ValueChanged.InvokeAsync(value));
        await SetStatus(2);
        check(Errors().SequenceEqual(["Actual start date is required when the phase status is Completed.",
                  "Actual end date is required when the phase status is Completed.",
                  "Planned hours are required when the phase status is Completed.",
                  "Actual hours are required when the phase status is Completed."]) &&
              renderer.TextContent().Contains("items need attention") && row.Phases[0].TaskStatus == 1,
            "Selecting Completed immediately requires both actual dates and both hours without changing the displayed row");
        await SetStatus(2);
        check(Errors().Count == 4, "Repeated completion validation does not duplicate date or hour warnings");
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 0 && grid.IsRowInEditMode(row),
            "The page prevents saving Completed with empty actual dates or hours");
        foreach (var button in renderer.Components<RadzenButton>().Where(b => b.Text == "Locate").ToList())
            await renderer.Dispatcher.InvokeAsync(() => button.Click.InvokeAsync(new MouseEventArgs()));
        check(js.FocusTargets.SequenceEqual(["WBS_Edit_101_ActualStartDate", "WBS_Edit_101_ActualEndDate",
                "WBS_Edit_101_PlanManHour", "WBS_Edit_101_ActualManHour"]),
            "Each completion warning's Locate button focuses its respective date or hours editor");
        await SetHours("PlanManHour", 0);
        check(Errors().Count == 3 && !Errors().Any(error => error.Contains("Planned hours")),
            "Entering zero planned hours clears its completion requirement immediately");
        await SetHours("ActualManHour", 0);
        check(Errors().Count == 2 && draft.Phases[0].ActualManHour == 0 && row.Phases[0].ActualManHour == null,
            "Entering zero actual hours clears its completion requirement without changing saved data");
        await SetHours("ActualManHour", null);
        check(Errors().Count == 3 && Errors().Last().Contains("Actual hours are required"),
            "Clearing actual hours while Completed restores the actual-hours warning");
        await SetHours("ActualManHour", 4.5m);
        await SetActualDate("ActualEndDate", new DateTime(2026, 10, 2));
        check(Errors().Single().Contains("Actual start date is required"),
            "Entering a completion date refreshes the existing actual start requirement");
        await SetActualDate("ActualStartDate", new DateTime(2026, 10, 1));
        check(Errors().Count == 0 && draft.Phases[0].ActualEndDate == new DateTime(2026, 10, 2),
            "Valid actual dates clear the completion warning immediately");
        await SetActualDate("ActualStartDate", null);
        check(Errors().Single() == "Actual start date is required when the phase status is Completed.",
            "Clearing the actual start while Completed restores exactly one start date warning");
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 0 && grid.IsRowInEditMode(row),
            "The page prevents saving Completed with an empty actual start and a populated end date");
        await SetActualDate("ActualStartDate", new DateTime(2026, 10, 1));
        await SetActualDate("ActualEndDate", null);
        check(Errors().Single().Contains("phase status is Completed"),
            "Clearing the end date while still Completed immediately restores the warning");
        await SetStatus(1);
        await SetActualDate("ActualStartDate", null);
        check(Errors().Count == 0 && draft.Phases[0].ActualEndDate == null,
            "Changing away from Completed clears its date requirement and allows empty actual dates");
        js.FocusTargets.Clear();
        var requests = service.GridRequests.Count;
        await Call("RefreshClick");
        await Call("LoadData", new LoadDataArgs { Skip = 10, Top = 10 });
        await Call("HandleProjectChanged", 2);
        await Call("OnSelectedPhasesChanged", new[] { 2 });
        await Call("OnColumnFilterChanged", "Remark_0", "Changed filter");
        await Call("ClearAllFiltersClick");
        await Call("EditRow", new WBSGridRowDTO { TaskId = 99 });
        check(service.GridRequests.Count == requests && Field<int>("projectId") == 1 && ReferenceEquals(Field<WBSGridRowDTO>("editDraft"), draft) &&
              Field<IEnumerable<int>>("selectedPhases").SequenceEqual([1, 2]) && Field<Dictionary<string, string>>("columnFilters").Count == 0,
            "Refresh, project changes, phase changes, filters, and a second edit cannot replace the draft");
        await Call("CancelEdit", row);
        check(!grid.IsRowInEditMode(row) && grid.AllowPaging && grid.AllowSorting && grid.AllowFiltering &&
              row.Phases[0].AssigneeId == 1 && row.Phases[0].CustomColumns!.Single(c => c.Id == 22).Value == "Original custom text" && service.SavedRequests.Count == 0,
            "Cancel restores grid controls and leaves all displayed and stored values unchanged");
        await Call("EditRow", row);
        draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[0].PlanEndDate = draft.Phases[0].PlanStartDate!.Value.AddDays(-1);
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 0 && Errors().Count > 0 && grid.IsRowInEditMode(row),
            "Invalid dates show an error and keep the row in edit mode without saving");
        await SetStatus(2);
        check(Errors().Count == 5 && Errors().Any(error => error.Contains("Planned end date")),
            "Immediate completion validation preserves unrelated field warnings");
        await SetStatus(1);
        check(Errors().Single().Contains("Planned end date"),
            "Changing status clears only date and status warnings for the relevant phase");
        await renderer.Dispatcher.InvokeAsync(() => renderer.Components<RadzenButton>().Single(b => b.Text == "Locate").Click.InvokeAsync(new MouseEventArgs()));
        check(js.FocusTargets.SequenceEqual(["WBS_Edit_101_PlanEndDate"]),
            "The rendered Locate button focuses the date editor that needs correction");
        draft.Phases[0].PlanEndDate = row.Phases[0].PlanEndDate;
        draft.Phases[0].Remark = "Saved remark";
        service.FailSave = true;
        await Call("SaveRow", row);
        check(grid.IsRowInEditMode(row) && ReferenceEquals(Field<WBSGridRowDTO>("editDraft"), draft) &&
              Errors().Single().Contains("Simulated save failure") && row.Phases[0].Remark == "Original remark",
            "A failed save restores Radzen edit mode and preserves the draft for retry");
        check(!renderer.Components<RadzenButton>().Any(b => b.Text == "Locate"),
            "A general save failure does not display a misleading Locate button");
        service.FailSave = false;
        service.SaveWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        draft.Phases[0].AssigneeId = 2;
        await SetHours("PlanManHour", 3.5m);
        await SetHours("ActualManHour", 4.75m);
        draft.Phases[0].InternalReviewerId = null;
        draft.Phases[0].CustomColumns!.Single(c => c.Id == 24).Value = "7.25";
        var saving = Call("SaveRow", row);
        await service.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Call("SaveRow", row);
        await Call("CancelEdit", row);
        await Call("LocateField", 101, "PlanEndDate");
        check(Field<bool>("isSavingRow") && service.SavedRequests.Count == 2 && ReferenceEquals(Field<WBSGridRowDTO>("editDraft"), draft),
            "A save in progress cannot be submitted again or cancelled");
        check(js.FocusTargets.Count == 1, "Locate does not move focus while a save is in progress");
        service.SaveWait.TrySetResult(true);
        await saving.WaitAsync(TimeSpan.FromSeconds(10));
        var saved = service.SavedRequests.Last();
        check(!grid.IsRowInEditMode(row) && Field<WBSGridRowDTO?>("editDraft") == null &&
              row.Phases[0].Remark == "Saved remark" && row.Phases[0].AssigneeName == "Reviewer" && row.Phases[0].InternalReviewerName == "" &&
              saved.ProjectId == 1 && saved.TaskId == 9 && saved.Phases.Count == 1 && saved.Phases[0].TaskDetailId == 501 &&
              saved.Phases[0].Values.PlanManHour == 3.5m && saved.Phases[0].Values.ActualManHour == 4.75m &&
              row.Phases[0].PlanManHour == 3.5m && row.Phases[0].ActualManHour == 4.75m &&
              saved.Phases[0].Values.CustomValues[24] == "7.25" && service.GridRequests.Count == requests + 1,
            "Successful retry saves stable IDs, updates display names, exits edit mode, and reloads the grid");
        await Call("EditRow", row);
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 2 && !grid.IsRowInEditMode(row),
            "Saving an unchanged row exits edit mode without a database write");

        await Call("OnSelectedPhasesChanged", Array.Empty<int>());
        check(!actions.Visible, "No phase selection hides the entire Actions column");
        await Call("OnSelectedPhasesChanged", new[] { 2 });
        check(actions.Visible && renderer.Components<Radzen.Blazor.RadzenButton>().Any(b => b.Text == "Add phase" && !b.Disabled) &&
              renderer.Components<Radzen.Blazor.RadzenButton>().Any(b => b.Icon == "edit" && !b.Disabled),
            "A selected empty phase offers Add phase and permits row editing");
        await Call("AddPhase", row, 1);
        draft = Field<WBSGridRowDTO>("editDraft");
        check(grid.IsRowInEditMode(row) && Field<HashSet<int>>("newPhaseIds").SetEquals([202]) &&
              draft.Phases[1].TaskStatus == 0 && !draft.Phases[1].HasTaskDetail && !row.Phases[1].HasTaskDetail && row.Phases[1].TaskStatus == null,
            "Add phase enters row editing and stages Not started without altering the displayed phase or inventing an ID");
        check(renderer.Components<WBSCellEditor>().Any(e => e.Phase.ProjectPhaseId == 202 && e.Column.Property == "AssigneeName") &&
              renderer.Components<WBSCellEditor>().Any(e => e.Column.CustomFieldId == 31) &&
              renderer.Components<WBSCellEditor>().Any(e => e.Column.CustomFieldId == 32) &&
              renderer.Components<WBSCellEditor>().All(e => e.Column.Property != "TaskName"),
            "New phase editors expose hidden required and optional fields while the task name stays read-only");
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 2 && Errors().Count >= 3 && grid.IsRowInEditMode(row),
            "An incomplete addition stays in edit mode and requires dates, an assignee, and hidden required values");
        await renderer.Dispatcher.InvokeAsync(() => renderer.Components<RadzenDropDown<byte?>>()
            .Single(c => c.Name == "Edit_202_TaskStatus").ValueChanged.InvokeAsync(2));
        check(Errors().Count == 7 && Errors().Count(error => error.Contains("phase status is Completed")) == 4,
            "A staged new phase immediately requires both actual dates and both hours beside its other requirements");
        await renderer.Dispatcher.InvokeAsync(() => renderer.Components<RadzenDropDown<byte?>>()
            .Single(c => c.Name == "Edit_202_TaskStatus").ValueChanged.InvokeAsync(0));
        var locateButtons = renderer.Components<RadzenButton>().Where(b => b.Text == "Locate").ToList();
        check(locateButtons.Count == 3, "Incomplete additions have Locate actions for dates, assignee, and the hidden required field");
        foreach (var button in locateButtons)
            await renderer.Dispatcher.InvokeAsync(() => button.Click.InvokeAsync(new MouseEventArgs()));
        check(js.FocusTargets.Skip(1).SequenceEqual(["WBS_Edit_202_PlanStartDate", "WBS_Edit_202_AssigneeName", "WBS_Edit_202_CustomField_31"]),
            "Locate addresses the new phase and its additional hidden field by ID");
        await renderer.Dispatcher.InvokeAsync(async () =>
            await renderer.Components<RadzenTextBox>().Single(c => c.Name == "Edit_202_CustomField_31").ValueChanged.InvokeAsync("Private detail"));
        check(draft.Phases[1].CustomColumns!.Single(c => c.Id == 31).Value == "Private detail" &&
              row.Phases[1].CustomColumns!.Single(c => c.Id == 31).Value == "",
            "A hidden new-phase editor writes only to its row draft");
        await Call("RemoveNewPhase", row, 1);
        await Call("LocateField", 202, "CustomField_31");
        check(js.FocusTargets.Count == 4, "Removed additions discard their stale Locate targets");
        check(Field<HashSet<int>>("newPhaseIds").Count == 0 && draft.Phases[1].TaskStatus == null &&
              draft.Phases[1].CustomColumns!.Single(c => c.Id == 31).Value == "" &&
              renderer.Components<WBSCellEditor>().All(e => e.Phase.ProjectPhaseId != 202),
            "Removing a pending addition restores its empty snapshot and hides its extra editors");
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 2 && !grid.IsRowInEditMode(row),
            "Saving after removing the only addition performs no database write");
        await Call("AddPhase", row, 1);
        Field<WBSGridRowDTO>("editDraft").Phases[1].Remark = "Cancelled addition";
        await Call("CancelEdit", row);
        check(!row.Phases[1].HasTaskDetail && row.Phases[1].Remark == null && Field<HashSet<int>>("newPhaseIds").Count == 0 && service.SavedRequests.Count == 2,
            "Cancel discards a new phase without inserting or modifying the displayed row");

        await Call("OnSelectedPhasesChanged", new[] { 1, 2 });
        await Call("AddPhase", row, 1);
        draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[0].Remark = "Edited alongside addition";
        draft.Phases[1].AssigneeId = 2;
        draft.Phases[1].PlanStartDate = new(2026, 10, 2);
        draft.Phases[1].PlanEndDate = new(2026, 10, 5);
        draft.Phases[1].CustomColumns!.Single(c => c.Id == 31).Value = "Required value";
        draft.Phases[1].CustomColumns!.Single(c => c.Id == 32).Value = "7.500";
        service.FailSave = true;
        await Call("SaveRow", row);
        check(grid.IsRowInEditMode(row) && Field<HashSet<int>>("newPhaseIds").SetEquals([202]) &&
              ReferenceEquals(Field<WBSGridRowDTO>("editDraft"), draft) && !row.Phases[1].HasTaskDetail,
            "A failed mixed save preserves the pending addition and existing edits for retry");
        service.FailSave = false;
        requests = service.GridRequests.Count;
        await Call("SaveRow", row);
        saved = service.SavedRequests.Last();
        check(saved.Phases.Count == 2 && saved.Phases.Single(p => p.ProjectPhaseId == 202).IsNew &&
              saved.Phases.Single(p => p.ProjectPhaseId == 202).TaskDetailId == null &&
              saved.Phases.Single(p => p.ProjectPhaseId == 202).Values.CustomValues.Keys.Order().SequenceEqual([31, 32, 33]) &&
              !saved.Phases.Single(p => p.ProjectPhaseId == 101).IsNew,
            "The page sends both the addition with hidden fields and its existing-phase edit in one request");
        check(!grid.IsRowInEditMode(row) && Field<HashSet<int>>("newPhaseIds").Count == 0 &&
              row.Phases[1].TaskDetialId == 1102 && row.Phases[1].HasTaskDetail && row.Phases[1].TaskName == "Loaded task" &&
              row.Phases[1].AssigneeName == "Reviewer" && row.Phases[1].CustomColumns!.Single(c => c.Id == 32).Value == "7.500" &&
              row.Phases[0].Remark == "Edited alongside addition" && service.GridRequests.Count == requests + 1,
            "A successful addition applies generated IDs and display data, clears its draft, and reloads the grid");
        await Call("EditRow", row);
        draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[1].Remark = "Later update";
        await Call("SaveRow", row);
        check(service.SavedRequests.Last().Phases.Single().TaskDetailId == 1102 && !service.SavedRequests.Last().Phases.Single().IsNew &&
              !service.SavedRequests.Last().Phases.Single().Values.CustomValues.ContainsKey(31),
            "A newly created phase supports later edits as an existing record without exposing hidden fields again");

        var notifications = renderer.ServicesForChecks.GetRequiredService<NotificationService>();
        var exportItem = new RadzenSplitButtonItem { Value = "xlsx" };
        await Call("EditRow", row);
        requests = service.GridRequests.Count;
        await Call("ExportClick", exportItem);
        check(service.GridRequests.Count == requests && js.Downloads.Count == 0,
            "Export cannot discard or include an unsaved row draft");
        await Call("CancelEdit", row);
        await Call("OnSelectedPhasesChanged", Array.Empty<int>());
        Field<Dictionary<string, string>>("columnFilters")["TaskName_0"] = "No matching task";
        typeof(TaskDetails).GetField("currentSkip", flags)!.SetValue(page, 10);
        service.ExportData = WBSExcelExportChecks.Fixture();
        for (var id = 3; id <= 12; id++)
        {
            var additional = service.ExportData.Rows[0].Clone();
            additional.TaskId = id;
            additional.Phases.ForEach(p => { p.TaskId = id; p.TaskName = $"Task {id}"; });
            service.ExportData.Rows.Add(additional);
        }
        js.DownloadWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        js.DownloadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        requests = service.GridRequests.Count;
        var exporting = Call("ExportClick", exportItem);
        await js.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Call("ExportClick", exportItem);
        await Call("EditRow", row);
        check(Field<bool>("isExportInProgress") && service.GridRequests.Count == requests + 1 &&
            !grid.IsRowInEditMode(row), "Export stays busy through stream download and prevents duplicate export or editing");
        js.DownloadWait.TrySetResult(true);
        await exporting.WaitAsync(TimeSpan.FromSeconds(30));
        check(js.Downloads.Count == 1 && js.Downloads[0].Name.StartsWith("Selected project_WBS_") &&
            js.Downloads[0].Name.EndsWith(".xlsx") && !Field<bool>("isExportInProgress"),
            "The actual Excel handler downloads a named workbook and clears its busy state");
        using (var downloaded = new XLWorkbook(new MemoryStream(js.Downloads[0].Bytes)))
        {
            var sheet = downloaded.Worksheet("Tasks");
            check(sheet.LastRowUsed()!.RowNumber() == 14 && sheet.Cell(3, 2).GetString() == "=Task name" &&
                sheet.Cell(14, 2).GetString() == "Task 12" && sheet.Cell(1, 21).GetString() == "Testing",
                "Page export fetches all 12 records and all phases despite filters, paging, and no selected phases");
        }
        check(ReferenceEquals(Field<List<WBSGridRowDTO>>("allWBSTasks")[0], row) &&
            Field<Dictionary<string, string>>("columnFilters")["TaskName_0"] == "No matching task" &&
            Field<int>("currentSkip") == 10 && service.SavedRequests.Count == 5,
            "Excel export does not change the grid state or save any task records");

        js.FailDownload = true;
        await Call("ExportClick", exportItem);
        check(!Field<bool>("isExportInProgress") && notifications.Messages.Last().Summary == "Excel export failed",
            "A download failure displays an error and makes Export available for retry");
        js.FailDownload = false;
        service.FailGridLoad = true;
        await Call("ExportClick", exportItem);
        check(!Field<bool>("isExportInProgress") && js.Downloads.Count == 1,
            "A data-loading failure clears export busy state without creating a partial download");
        service.FailGridLoad = false;
        js.DownloadWait = null;
        await Call("ExportClick", exportItem);
        check(js.Downloads.Count == 2 && !Field<bool>("isExportInProgress"), "Excel export succeeds after a failed attempt");
        requests = service.GridRequests.Count;
        await Call("ExportClick", new object?[] { null });
        check(service.GridRequests.Count == requests && js.Downloads.Count == 2 &&
            renderer.Components<RadzenSplitButtonItem>().Select(item => item.Value).SequenceEqual(["xlsx", "xlsx-filtered"]),
            "The Export menu offers both Excel scopes and a parent-button event cannot start an unintended export");
        var menuItems = renderer.Components<WBSExportMenuItem>();
        var tooltipService = renderer.ServicesForChecks.GetRequiredService<TooltipService>();
        var summaries = new List<TooltipOptions>();
        void OnInfoOpen(ElementReference _, Type __, TooltipOptions options) => summaries.Add(options);
        tooltipService.OnOpen += OnInfoOpen;
        try
        {
            foreach (var menuItem in menuItems)
                await renderer.Dispatcher.InvokeAsync(() => typeof(WBSExportMenuItem).GetMethod("ShowInfo", flags)!.Invoke(menuItem, null));
            check(summaries.Count == 2 && summaries.All(summary => summary.Position == TooltipPosition.Bottom) &&
                summaries[0].Text!.Contains("regardless of grid filters") && summaries[1].Text!.Contains("across every page") &&
                summaries[1].Text!.Contains("visible phase groups"),
                "Each export info icon opens a bottom Radzen tooltip explaining its actual scope");
            check(menuItems.Single(menu => menu.Value == "xlsx-filtered").Disabled &&
                service.GridRequests.Count == requests && js.Downloads.Count == 2,
                "Export information remains available for a disabled option without querying or downloading data");
        }
        finally { tooltipService.OnOpen -= OnInfoOpen; tooltipService.Close(); }
    }

    private static async Task CheckFilteredExportAsync(FirstLoadRenderer renderer, TaskDetails page, FirstLoadService service,
        NoOpJSRuntime js, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)(typeof(TaskDetails).GetField(name, flags)?.GetValue(page)
            ?? typeof(TaskDetails).GetProperty(name, flags)?.GetValue(page))!;
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        var item = new RadzenSplitButtonItem { Value = "xlsx-filtered" };
        var data = WBSExcelExportChecks.Fixture();
        foreach (var row in data.Rows)
            row.Phases = data.Phases.Select(phase => row.Phases.Single(p => p.ProjectPhaseId == phase.ProjectPhaseId)).ToList();
        for (var id = 3; id <= 14; id++)
        {
            var row = data.Rows[1].Clone();
            row.TaskId = id;
            row.Phases.ForEach(phase => { phase.TaskId = id; phase.TaskName = $"Task {id:00}"; });
            data.Rows.Add(row);
        }
        service.ExportData = data;
        await Call("ClearAllFiltersClick");
        await Call("OnSelectedPhasesChanged", new[] { 1 });
        Field<Dictionary<string, string>>("columnFilters")["TaskName_0"] = "Task ";
        await Call("LoadData", new LoadDataArgs { Skip = 2, Top = 2, OrderBy = "TaskName_0 desc" });
        var expected = data.Rows.Where(row => row.Phases[0].TaskName!.Contains("Task "))
            .OrderByDescending(row => row.Phases[0].TaskName).Select(row => row.Phases[0].TaskName).ToArray();
        check(Field<int>("count") == 13 && Field<List<WBSGridRowDTO>>("allWBSTasks").Count == 2 &&
            !renderer.Components<RadzenSplitButtonItem>().Single(i => i.Value == "xlsx-filtered").Disabled,
            "Filtered Excel is available for all 13 matches even when the grid displays only two paged rows");

        // Verify deep snapshot isolation independently of when background generation finishes.
        var snapshot = (WBSGridDataDTO)typeof(TaskDetails).GetMethod("CaptureFilteredExport", flags)!.Invoke(page, null)!;
        var originalName = data.Phases[0].Name;
        var originalValue = data.Rows[1].Phases[0].CustomColumns![0].Value;
        data.Phases[0].Name = "Changed metadata";
        data.Rows[1].Phases[0].CustomColumns![0].Value = "Changed value";
        check(snapshot.Phases.Single().Name == originalName &&
            snapshot.Rows.Single(row => row.TaskId == 1).Phases[0].CustomColumns![0].Value == originalValue,
            "Filtered export snapshots copy both phase metadata and nested row custom values");
        data.Phases[0].Name = originalName;
        data.Rows[1].Phases[0].CustomColumns![0].Value = originalValue;

        var downloads = js.Downloads.Count;
        var requests = service.GridRequests.Count;
        var saves = service.SavedRequests.Count;
        js.DownloadWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        js.DownloadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var exporting = Call("ExportClick", item);
        await js.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Call("ExportClick", item);
        check(service.GridRequests.Count == requests && Field<bool>("isExportInProgress"),
            "Filtered export reuses loaded matches without a database reload and guards duplicate downloads");
        await Call("OnSelectedPhasesChanged", new[] { 2 });
        await Call("LoadData", new LoadDataArgs { Skip = 4, Top = 3, OrderBy = "TaskName_0 asc" });
        js.DownloadWait.TrySetResult(true);
        await exporting.WaitAsync(TimeSpan.FromSeconds(30));
        js.DownloadWait = null;
        var download = js.Downloads[downloads];
        using (var workbook = new XLWorkbook(new MemoryStream(download.Bytes)))
        {
            var sheet = workbook.Worksheet("Tasks");
            check(sheet.LastRowUsed()!.RowNumber() == expected.Length + 2 &&
                Enumerable.Range(3, expected.Length).Select(index => sheet.Cell(index, 2).GetString()).SequenceEqual(expected),
                "Filtered Excel exports every matching page in descending grid order without reordering task IDs");
            check(sheet.Cell(1, 3).GetString() == "Development" && sheet.LastColumnUsed()!.ColumnNumber() == 20 &&
                !sheet.CellsUsed().Any(cell => cell.GetString() is "Testing" or "Photo" or "Hidden secret" || cell.GetString().Contains("PHOTO") || cell.GetString().Contains("SECRET")),
                "Filtered Excel includes only the captured visible phase and excludes photos, hidden fields and Actions");
            check(sheet.Cell(3, 1).GetDouble() == 1 && sheet.SheetView.SplitRow == 2 && sheet.SheetView.SplitColumn == 2 &&
                !sheet.CellsUsed().Any(cell => cell.HasFormula),
                "Filtered Excel keeps grouped headers, shared numbering, frozen headers and literal text protection");
        }
        check(js.Downloads.Count == downloads + 1 && download.Name.Contains("_WBS_Filtered_") &&
            !Field<bool>("isExportInProgress") && service.SavedRequests.Count == saves &&
            Field<int>("currentSkip") == 4 && Field<IEnumerable<int>>("selectedPhases").SequenceEqual([2]),
            "A filtered download preserves the user's subsequent grid changes and does not save any data");

        await Call("EditRow", Field<List<WBSGridRowDTO>>("allWBSTasks").First());
        await Call("ExportClick", item);
        check(js.Downloads.Count == downloads + 1, "Filtered export cannot include an unsaved row draft");
        await Call("CancelEdit", Field<List<WBSGridRowDTO>>("allWBSTasks").First());
        await Call("OnSelectedPhasesChanged", Array.Empty<int>());
        await Call("ExportClick", item);
        check(js.Downloads.Count == downloads + 1 && renderer.Components<RadzenSplitButtonItem>().Single(i => i.Value == "xlsx-filtered").Disabled,
            "Filtered export is disabled when no phase group is visible");
        await Call("OnSelectedPhasesChanged", new[] { 1 });
        await Call("OnColumnFilterChanged", "TaskName_0", "Pending filter");
        await Call("ExportClick", item);
        check(js.Downloads.Count == downloads + 1, "A pending debounced filter cannot export the previous result");
        await Call("CancelPendingFilterReload");
        Field<Dictionary<string, string>>("columnFilters")["TaskName_0"] = "No matching task";
        await Call("LoadData", new LoadDataArgs { Top = 2 });
        await Call("ExportClick", item);
        check(js.Downloads.Count == downloads + 1 && Field<int>("count") == 0 && Field<bool>("IsFilteredExportUnavailable"),
            "No matching rows disables filtered export without disabling full-project export");
        check(!renderer.Components<RadzenSplitButton>().Single().Disabled,
            "Full-project Excel remains available when filters return no rows");
        Field<Dictionary<string, string>>("columnFilters").Clear();
        await Call("LoadData", new LoadDataArgs { Top = 2 });
        service.FailGridLoad = true;
        await Call("LoadData", new LoadDataArgs { Top = 2 });
        await Call("ExportClick", item);
        check(js.Downloads.Count == downloads + 1 && Field<List<WBSGridRowDTO>?>("filteredExportRows") == null,
            "A failed reload invalidates all cached filtered rows instead of exporting stale results");
        await Call("HandleProjectChanged", 2);
        check(Field<List<WBSGridRowDTO>?>("filteredExportRows") == null && Field<bool>("IsFilteredExportUnavailable"),
            "Changing project cannot reuse the previous project's filtered export data");
        service.FailGridLoad = false;
        await Call("HandleProjectChanged", 1);
        await Call("LoadData", new LoadDataArgs { Top = 2 });
        await Call("ExportClick", item);
        check(js.Downloads.Count == downloads + 2 && !Field<bool>("isExportInProgress"),
            "A successful grid reload restores filtered export after a failure or project change");

        // Restore the original one-task fixture for the existing removal checks.
        service.ExportData = null;
        await Call("ClearAllFiltersClick");
        await Call("RefreshClick");
        await Call("OnSelectedPhasesChanged", new[] { 1 });
        await Call("LoadData", new LoadDataArgs { Top = 10 });
        var editable = Field<List<WBSGridRowDTO>>("allWBSTasks").Single();
        await Call("EditRow", editable);
        Field<WBSGridRowDTO>("editDraft").Phases.Single(phase => phase.HasTaskDetail).Remark = "Saved before a failed reload";
        service.FailGridLoad = true;
        saves = service.SavedRequests.Count;
        await Call("SaveRow", editable);
        check(service.SavedRequests.Count == saves + 1 && !Field<bool>("HasPendingEdit") &&
            Field<List<WBSGridRowDTO>?>("filteredExportRows") == null && Field<bool>("IsFilteredExportUnavailable"),
            "Committed row changes invalidate filtered export when the post-save reload fails");
        service.FailGridLoad = false;
        await Call("LoadData", new LoadDataArgs { Top = 10 });
    }

    private sealed class FirstLoadRenderer(IServiceProvider services)
        : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        private int rootId;
        public IServiceProvider ServicesForChecks => services;
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
        protected override void HandleException(Exception exception) =>
            throw new InvalidOperationException("First-load rendering failed", exception);

        public async Task<TaskDetails> RenderPageAsync()
        {
            var page = (TaskDetails)InstantiateComponent(typeof(TaskDetails));
            rootId = AssignRootComponentId(page);
            await RenderRootComponentAsync(rootId, ParameterView.Empty);
            return page;
        }

        public List<T> Components<T>() where T : IComponent
        {
            var components = new List<T>();
            void Visit(int id)
            {
                var frames = GetCurrentRenderTreeFrames(id);
                for (var i = 0; i < frames.Count; i++)
                    if (frames.Array[i].FrameType == RenderTreeFrameType.Component)
                    {
                        if (frames.Array[i].Component is T component) components.Add(component);
                        Visit(frames.Array[i].ComponentId);
                    }
            }
            Visit(rootId);
            return components;
        }

        public bool HasElementClass<T>(string className, Func<T, bool> predicate) where T : IComponent
        {
            bool HasClass(int id)
            {
                var frames = GetCurrentRenderTreeFrames(id);
                return Enumerable.Range(0, frames.Count).Any(i => frames.Array[i].FrameType == RenderTreeFrameType.Attribute &&
                    frames.Array[i].AttributeName == "class" && frames.Array[i].AttributeValue is string classes &&
                    classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(className));
            }
            bool Visit(int id)
            {
                var frames = GetCurrentRenderTreeFrames(id);
                for (var i = 0; i < frames.Count; i++)
                    if (frames.Array[i].FrameType == RenderTreeFrameType.Component)
                    {
                        var child = frames.Array[i];
                        if (child.Component is T component && predicate(component) && HasClass(child.ComponentId)) return true;
                        if (Visit(child.ComponentId)) return true;
                    }
                return false;
            }
            return Visit(rootId);
        }

        public string TextContent()
        {
            var text = new System.Text.StringBuilder();
            void Visit(int id)
            {
                var frames = GetCurrentRenderTreeFrames(id);
                for (var i = 0; i < frames.Count; i++)
                {
                    var frame = frames.Array[i];
                    if (frame.FrameType == RenderTreeFrameType.Text) text.Append(frame.TextContent);
                    else if (frame.FrameType == RenderTreeFrameType.Markup) text.Append(frame.MarkupContent);
                    else if (frame.FrameType == RenderTreeFrameType.Component) Visit(frame.ComponentId);
                }
            }
            Visit(rootId);
            return text.ToString();
        }
    }

    private sealed class NoOpJSRuntime : IJSRuntime
    {
        public string LocalDate { get; set; } = "2026-10-07";
        public List<string> FocusTargets { get; } = [];
        public List<(string Name, byte[] Bytes)> Downloads { get; } = [];
        public bool FailDownload { get; set; }
        public TaskCompletionSource<bool>? DownloadWait { get; set; }
        public TaskCompletionSource<bool> DownloadStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "projectLensUi.getLocalDate")
                return ValueTask.FromResult((TValue)(object)LocalDate);
            if (identifier == "projectLensUi.downloadExcel")
                return new ValueTask<TValue>(DownloadAsync<TValue>(args!));
            if (identifier == "projectLensUi.focusWbsEditor")
            {
                FocusTargets.Add((string)args![0]!);
                return ValueTask.FromResult((TValue)(object)true);
            }
            return ValueTask.FromResult(default(TValue)!);
        }
        private async Task<TValue> DownloadAsync<TValue>(object?[] args)
        {
            if (FailDownload) throw new JSException("Simulated download failure");
            DownloadStarted.TrySetResult(true);
            if (DownloadWait != null) await DownloadWait.Task;
            var reference = (DotNetStreamReference)args[1]!;
            using var bytes = new MemoryStream();
            await reference.Stream.CopyToAsync(bytes);
            Downloads.Add(((string)args[0]!, bytes.ToArray()));
            return default!;
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/task-details");
        protected override void NavigateToCore(string uri, bool forceLoad) => throw new NotSupportedException();
        protected override void SetNavigationLockState(bool value) { }
    }

    private sealed class FirstLoadService : IWBSService
    {
        public List<(int ProjectId, int TaskId)> RemovalRequests { get; } = [];
        public bool FailRemoval { get; set; }
        public TaskCompletionSource<bool>? RemovalWait { get; set; }
        public TaskCompletionSource<bool> RemovalStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<bool> RemoveWBSRowAsync(int projectId, int taskId)
        {
            RemovalRequests.Add((projectId, taskId));
            RemovalStarted.TrySetResult(true);
            if (RemovalWait != null) await RemovalWait.Task;
            if (FailRemoval) throw new InvalidOperationException("Simulated removal failure");
            return (ExportData ?? data).Rows.RemoveAll(r => r.TaskId == taskId) > 0;
        }
        public List<WBSStaffOptionDTO> StaffOptions { get; set; } = [new() { Id = 1, Name = "Assignee" }, new() { Id = 2, Name = "Reviewer" }];
        public Task<List<WBSStaffOptionDTO>> GetWBSStaffOptionsAsync() => Task.FromResult(StaffOptions);
        public List<WBSRowUpdateRequestDTO> SavedRequests { get; } = [];
        public bool FailSave { get; set; }
        public bool FailGridLoad { get; set; }
        public WBSGridDataDTO? ExportData { get; set; }
        public TaskCompletionSource<bool>? SaveWait { get; set; }
        public TaskCompletionSource<bool> SaveStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request)
        {
            SavedRequests.Add(request);
            if (FailSave) throw new InvalidOperationException("Simulated save failure");
            SaveStarted.TrySetResult(true);
            if (SaveWait != null) await SaveWait.Task;
            return new()
            {
                TaskDetailIds = request.Phases.Where(p => !p.IsRemoved).ToDictionary(p => p.ProjectPhaseId, p => p.TaskDetailId ?? 900 + p.ProjectPhaseId),
                RemovedPhaseIds = request.Phases.Where(p => p.IsRemoved).Select(p => p.ProjectPhaseId).ToHashSet()
            };
        }
        private readonly WBSGridDataDTO data;
        public TaskCompletionSource<bool> ProjectRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<List<ProjectResponseDto>> Projects { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<int> GridRequests { get; } = new();
        public List<int> TeamRequests { get; } = new();
        public List<int> PhaseRequests { get; } = new();
        public List<int> CountRequests { get; } = new();
        public TaskCompletionSource<bool>? NextGridLoad { get; set; }

        public FirstLoadService(bool hasRows)
        {
            data = new()
            {
                Phases = [new() { PhaseId = 1, ProjectPhaseId = 101, Name = "Development", CustomColumns = CustomFields() }, new() { PhaseId = 2, ProjectPhaseId = 202, Name = "Missing phase", CustomColumns = MissingFields() }],
                Rows = hasRows
                    ? [new() { TaskId = 9, Phases = [new() { TaskDetialId = 501, TaskId = 9, ProjectPhaseId = 101, ProjectPhaseMasterId = 1, TaskName = "Loaded task", AssigneeId = 1, AssigneeName = "Assignee", InternalReviewerId = 2, PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 5), TaskStatus = 1, Remark = "Original remark", CustomColumns = CustomFields() }, new() { TaskId = 9, ProjectPhaseId = 202, ProjectPhaseMasterId = 2, TaskStatus = null, CustomColumns = MissingFields() }] }]
                    : []
            };
        }

        private static List<WBSPhaseCustomColumnDto> CustomFields() =>
        [new() { Id = 22, ProjectPhaseId = 101, FieldName = "Custom text", DataType = "String", ShowInGrid = true, Value = "Original custom text" },
         new() { Id = 23, ProjectPhaseId = 101, FieldName = "Custom integer", DataType = "Integer", ShowInGrid = true, Value = "5" },
         new() { Id = 24, ProjectPhaseId = 101, FieldName = "Custom decimal", DataType = "Decimal", ShowInGrid = true, Value = "3.5" },
         new() { Id = 25, ProjectPhaseId = 101, FieldName = "Custom double", DataType = "Double", ShowInGrid = true, Value = "2.75" },
         new() { Id = 26, ProjectPhaseId = 101, FieldName = "Custom date", DataType = "DateTime", ShowInGrid = true, Value = "2026-10-01T00:00:00" }];

        private static List<WBSPhaseCustomColumnDto> MissingFields() =>
        [new() { Id = 31, ProjectPhaseId = 202, FieldName = "Hidden required", DataType = "String", IsRequired = true },
         new() { Id = 32, ProjectPhaseId = 202, FieldName = "Hidden optional", DataType = "Decimal" },
         new() { Id = 33, ProjectPhaseId = 202, FieldName = "Count", DataType = "Integer", ShowInGrid = true }];

        public Task<List<ProjectResponseDto>> GetActiveProjectsByTeamAsync(int teamId)
        {
            TeamRequests.Add(teamId);
            ProjectRequested.TrySetResult(true);
            return Projects.Task;
        }
        public Task<WBSGridDataDTO> GetWBSGridDataAsync(int projectId)
        {
            GridRequests.Add(projectId);
            if (FailGridLoad) throw new InvalidOperationException("Simulated loading failure");
            NextGridLoad?.TrySetResult(true);
            return Task.FromResult(ExportData ?? data);
        }
        public Task<int> GetDistinctTaskCountByProjectAsync(int projectId)
        {
            CountRequests.Add(projectId);
            return Task.FromResult(data.Rows.Count);
        }
        public Task<List<WBSPhaseDTO>> GetWBSPhasesByProjectIDAsync(int projectId)
        {
            PhaseRequests.Add(projectId);
            return Task.FromResult(data.Phases);
        }
        public Task<List<WBSGridRowDTO>> GetAllWBSTaskDetialAsync(int projectId) => throw new NotSupportedException();
        public Task<List<WBSPhaseDTO>> GetAllWBSPhasesAsync() => throw new NotSupportedException();
        public Task<List<CodePhaseDTO>> GetAllCodePhaseTaskDetailsAsync(int projectId) => throw new NotSupportedException();
        public Task<List<UTCreationPhaseDTO>> GetAllUTCreationPhaseTaskDetailsAsync(int projectId) => throw new NotSupportedException();
    }
}
#pragma warning restore BL0006
