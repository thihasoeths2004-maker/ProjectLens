using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Components.Features.Tasks.Pages;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

internal static partial class WBSFirstLoadChecks
{
    private static async Task CheckProgressAsync(Action<bool, string> check)
    {
        var monday = new DateTime(2026, 10, 5);
        var data = new WBSGridDataDTO
        {
            Phases =
            [
                new() { PhaseId = 1, ProjectPhaseId = 101, Name = "Development" },
                new() { PhaseId = 2, ProjectPhaseId = 202, Name = "Testing" },
                new() { PhaseId = 3, ProjectPhaseId = 303, Name = "Unused phase" }
            ]
        };
        WBSGridRowDTO Row(int id, params byte[] statuses) => new()
        {
            TaskId = id,
            Phases = data.Phases.Select((phase, index) => new WBSTaskDetailDTO
            {
                TaskId = id, ProjectPhaseId = phase.ProjectPhaseId, ProjectPhaseMasterId = phase.PhaseId,
                TaskDetialId = index < statuses.Length ? 1000 + id * 10 + index : null,
                TaskName = index < statuses.Length ? $"Task {id}" : null,
                TaskStatus = index < statuses.Length ? statuses[index] : null,
                AssigneeId = 1, InternalReviewerId = 2, PlanStartDate = monday, PlanEndDate = monday.AddDays(1),
                PlanManHour = 8, ActualManHour = 8,
                ActualStartDate = index < statuses.Length && statuses[index] is 1 or 2 ? monday : null,
                ActualEndDate = index < statuses.Length && statuses[index] == 2 ? monday.AddDays(1) : null
            }).ToList()
        };
        data.Rows = [Row(1, 2, 2), Row(2, 1, 4), Row(3, 3, 4), Row(4, 4, 4), Row(5, 0)];
        data.Rows[0].Phases[0].ActualEndDate = monday.AddDays(2);
        data.Rows[0].Phases[0].ActualManHour = 10;
        data.Rows[1].Phases[0].ActualManHour = 10;
        var service = new FirstLoadService(true) { ExportData = data };
        var js = new NoOpJSRuntime { LocalDate = "2026-10-07" };
        service.Projects.TrySetResult([new() { Id = 1, Name = "First project" }, new() { Id = 2, Name = "Next project" }]);
        using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
            .AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(new TestTeamAuthenticationStateProvider())
            .AddSingleton<IJSRuntime>(js).AddSingleton<NavigationManager, TestNavigationManager>()
            .AddSingleton<IWBSService>(service).BuildServiceProvider();
        await using var renderer = new FirstLoadRenderer(provider);
        var page = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderPageAsync());
        await renderer.Dispatcher.InvokeAsync(() => { });
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)typeof(TaskDetails).GetField(name, flags)!.GetValue(page)!;
        WBSProgressSummaryDTO Summary() => Field<WBSProgressSummaryDTO>("progressSummary");
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        check(service.GridRequests.SequenceEqual([1]) && Summary().Overall.Total == 5 && Summary().Overall.Overdue == 2 &&
              Summary().Overall.Completed == 1 && Summary().Overall.OnHold == 1 && Summary().Overall.Cancelled == 1 &&
              Summary().AsOfDate == monday.AddDays(2),
            "First render loads full-project summary with separate statuses and the browser's current date without extra queries");
        check(renderer.Components<RadzenTabsItem>().Select(tab => tab.Text).SequenceEqual(["Overall tasks", "By phase"]) &&
              renderer.Components<WBSProgressSummary>().Single().Summary == Summary(),
            "The WBS dropdown renders the selected Overall tasks and By phase tabbed design");

        var requests = service.GridRequests.Count;
        var statusInfo = renderer.Components<WBSProgressStatusInfo>().ToList();
        check(statusInfo.Select(info => info.Label).SequenceEqual(
                  ["Completed", "In progress", "Not started", "On hold", "Cancelled", "Overdue"]),
            "Each overall status card has its own labeled information control, including zero-count statuses");
        var popups = renderer.Components<RadzenPopup>().Where(popup =>
            popup.Attributes?.TryGetValue("class", out var classes) == true &&
            classes.ToString()!.Contains("wbs-progress-status-popup")).ToList();
        check(popups.Count == 6 && popups.Select(popup => popup.Attributes["id"]).Distinct().Count() == 6 &&
              popups.All(popup => popup.Lazy && popup.CloseOnClickOutside && popup.AutoFocusFirstElement && !popup.IsOpen),
            "Status help uses unique accessible lazy popovers with outside dismissal and keyboard focus");
        foreach (var info in statusInfo)
        {
            await renderer.Dispatcher.InvokeAsync(async () =>
                await (Task)typeof(WBSProgressStatusInfo).GetMethod("ToggleInfo", flags)!.Invoke(info, null)!);
            check(popups.Count(popup => popup.IsOpen) == 1 && renderer.TextContent().Contains("Overall tasks") &&
                  renderer.TextContent().Contains("By phase"), $"{info.Label} help opens with both counting explanations");
            if (info.Label == "Overdue")
                check(renderer.TextContent().Contains("An hour overrun is sufficient") &&
                      renderer.TextContent().Contains("Dates are not required for this calculation") &&
                      renderer.TextContent().Contains("Exceeding only days is not overdue") &&
                      renderer.TextContent().Contains("Equal hours are not overdue"),
                    "Overdue help explains the hours-only rule, date independence, and equal-hours boundary");
            await renderer.Dispatcher.InvokeAsync(async () =>
                await (Task)typeof(WBSProgressStatusInfo).GetMethod("CloseInfo", flags)!.Invoke(info, null)!);
            check(popups.All(popup => !popup.IsOpen), $"{info.Label} help closes without leaving an open panel");
        }
        check(service.GridRequests.Count == requests && Summary().Overall.Total == 5 && Summary().Overall.Overdue == 2,
            "Opening and closing status help leaves data requests and saved progress counts unchanged");
        var tabs = renderer.Components<RadzenTabs>().Single();
        await renderer.Dispatcher.InvokeAsync(() => tabs.SelectedIndexChanged.InvokeAsync(1));
        check(service.GridRequests.Count == requests && renderer.Components<WBSProgressCounts>().Count == 3 &&
              renderer.Components<WBSProgressCounts>().All(counts => counts.Compact) &&
              renderer.TextContent().Contains("Unused phase") && Summary().Phases[2].Unassigned == 5,
            "Switching summary tabs displays every phase, including unused phases, without reloading project data");
        var tooltipService = provider.GetRequiredService<TooltipService>();
        var tooltips = new List<TooltipOptions>();
        tooltipService.OnOpen += (_, _, options) => tooltips.Add(options);
        await renderer.Dispatcher.InvokeAsync(() => typeof(WBSProgressSummary).GetMethod("ShowDurationInfo", flags)!
            .Invoke(renderer.Components<WBSProgressSummary>().Single(), null));
        check(tooltips.Single().Position == TooltipPosition.Bottom && tooltips.Single().Text.Contains("actual man-hours exceed planned man-hours") &&
              tooltips.Single().Text.Contains("Dates are not required"),
            "The overdue explanation uses a bottom Radzen tooltip with the hours-only rule");
        check(renderer.TextContent().Contains("Man-hour based") && !renderer.TextContent().Contains("Weekdays only"),
            "The progress footer describes the current man-hour calculation");
        tooltipService.Close();

        await Call("LoadData", new LoadDataArgs { Skip = 2, Top = 1, OrderBy = "TaskName_0 desc" });
        check(Field<List<WBSGridRowDTO>>("allWBSTasks").Count == 1 && Summary().Overall.Total == 5,
            "Summary totals use all tasks regardless of grid paging or sorting");
        Field<Dictionary<string, string>>("columnFilters")["TaskName_0"] = "No match";
        await Call("LoadData", new LoadDataArgs { Top = 1 });
        check(Field<int>("count") == 0 && Summary().Overall.Total == 5 && Summary().Overall.Overdue == 2,
            "Grid filters returning no rows leave full-project progress and overdue counts intact");
        requests = service.GridRequests.Count;
        await Call("OnSelectedPhasesChanged", Array.Empty<int>());
        check(service.GridRequests.Count == requests && Summary().Phases.Count == 3 && Summary().Overall.Total == 5,
            "Clearing visible grid phases does not hide or narrow project summaries");

        await Call("ClearAllFiltersClick");
        await Call("OnSelectedPhasesChanged", new[] { 1 });
        var row = Field<List<WBSGridRowDTO>>("allWBSTasks").Single(row => row.TaskId == 1);
        await Call("EditRow", row);
        Field<WBSGridRowDTO>("editDraft").Phases[0].TaskStatus = 3;
        Field<WBSGridRowDTO>("editDraft").Phases[0].ActualManHour = 8;
        check(Summary().Overall.Completed == 1 && Summary().Overall.OnHold == 1,
            "Changing a row draft does not alter saved summary counts");
        await Call("CancelEdit", row);
        check(Summary().Overall.Completed == 1 && Summary().Overall.OnHold == 1,
            "Cancel leaves both summary categories unchanged");
        await Call("EditRow", row);
        var draft = Field<WBSGridRowDTO>("editDraft");
        draft.Phases[0].TaskStatus = 3;
        draft.Phases[0].ActualManHour = 8;
        service.FailSave = true;
        await Call("SaveRow", row);
        check(Summary().Overall.Completed == 1 && Summary().Overall.OnHold == 1 && Summary().Overall.Overdue == 2,
            "A failed save keeps the last saved status and duration totals");
        service.FailSave = false;
        service.FailGridLoad = true;
        await Call("SaveRow", row);
        check(Summary().Overall.Completed == 0 && Summary().Overall.OnHold == 2 && Summary().Overall.Overdue == 1 &&
              row.Phases[0].ActualEndDate == monday.AddDays(2) && row.Phases[0].ActualManHour == 8 &&
              Field<bool>("progressNeedsRefresh") && renderer.TextContent().Contains("Showing last saved data"),
            "Saving actual hours updates overdue without changing dates, even when the grid refresh fails");

        var dialogs = provider.GetRequiredService<DialogService>();
        var requested = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialogs.OnOpen += (title, _, _, _) => requested.TrySetResult(title!);
        var removedRow = Field<List<WBSGridRowDTO>>("allWBSTasks").Single(row => row.TaskId == 2);
        var removing = Call("RemoveRow", removedRow);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await renderer.Dispatcher.InvokeAsync(() => dialogs.Close(true));
        await removing.WaitAsync(TimeSpan.FromSeconds(10));
        check(service.RemovalRequests.SequenceEqual([(1, 2)]) && Summary().Overall.Total == 4 && Summary().Overall.Overdue == 0 &&
              Summary().Phases[0].Counts.Total == 4 && Field<bool>("progressNeedsRefresh"),
            "Whole-row removal updates full-project and phase summaries even when the grid refresh fails");
        service.FailGridLoad = false;
        await Call("RefreshClick");
        check(Summary().Overall.Total == 4 && !Field<bool>("progressNeedsRefresh"),
            "A successful refresh clears the summary refresh hint");

        service.FailGridLoad = true;
        await Call("HandleProjectChanged", 2);
        check(Field<WBSProgressSummaryDTO?>("progressSummary") == null && Field<WBSGridDataDTO?>("progressData") == null,
            "Changing projects clears the previous summary before the next grid request");
        // A DOM-free renderer cannot issue every browser-driven grid request.
        await Call("LoadData", new LoadDataArgs { Top = 10 });
        check(Field<WBSProgressSummaryDTO?>("progressSummary") == null && Field<bool>("progressNeedsRefresh") &&
              renderer.TextContent().Contains("Progress unavailable"),
            "A new-project load failure shows unavailable progress instead of the previous project's totals");
        service.ExportData = new()
        {
            Phases = [new() { PhaseId = 1, ProjectPhaseId = 401, Name = "Next project phase" }],
            Rows = [new() { TaskId = 99, Phases = [new() { TaskDetialId = 999, ProjectPhaseId = 401, TaskStatus = 0 }] }]
        };
        service.FailGridLoad = false;
        await Call("RefreshClick");
        check(Field<int>("progressProjectId") == 2 && Summary().Overall.Total == 1 && Summary().Phases.Single().Name == "Next project phase",
            "Retrying a new project replaces both summary categories with that project's records");
        js.LocalDate = "2026-10-08";
        await Call("RefreshClick");
        check(Summary().AsOfDate == monday.AddDays(3), "Refreshing advances the summary's browser-local calculation date");
    }
}
