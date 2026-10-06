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
    private static async Task CheckCustomTypesAsync(Action<bool, string> check)
    {
        var fields = new List<WBSPhaseCustomColumnDto>
        {
            new() { Id = 101, FieldName = "Description", DataType = "Text", ShowInGrid = true, Value = "Original" },
            new() { Id = 102, FieldName = "Amount", DataType = "Number", ShowInGrid = true, Value = "1.25" },
            new() { Id = 103, FieldName = "Recorded", DataType = "Date", ShowInGrid = true, Value = "2026-10-01" },
            new() { Id = 104, FieldName = "Approved", DataType = "Boolean", ShowInGrid = true, IsRequired = true, Value = "" }
        };
        var row = new WBSGridRowDTO { TaskId = 9, Phases = [new()
        {
            TaskDetialId = 501, TaskId = 9, TaskName = "Typed task", ProjectPhaseId = 101, ProjectPhaseMasterId = 1,
            AssigneeId = 1, TaskStatus = 1, PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 2),
            CustomColumns = fields.Select(field => field.Clone()).ToList()
        }] };
        var service = new FirstLoadService(true) { ExportData = new()
        {
            Phases = [new() { PhaseId = 1, ProjectPhaseId = 101, Name = "Typed phase", CustomColumns = fields }], Rows = [row]
        } };
        service.Projects.TrySetResult([new() { Id = 1, Name = "Typed project" }]);
        using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
            .AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(new TestTeamAuthenticationStateProvider())
            .AddSingleton<IJSRuntime, NoOpJSRuntime>().AddSingleton<NavigationManager, TestNavigationManager>()
            .AddSingleton<IWBSService>(service).BuildServiceProvider();
        await using var renderer = new FirstLoadRenderer(provider);
        var page = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderPageAsync());
        await renderer.Dispatcher.InvokeAsync(() => { });
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        async Task Call(string name, params object?[] arguments) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(TaskDetails).GetMethod(name, flags)!.Invoke(page, arguments);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        await Call("EditRow", row);
        var boolean = renderer.Components<RadzenDropDown<bool?>>().Single(control => control.Name == "Edit_101_CustomField_104");
        var date = renderer.Components<RadzenDatePicker<DateTime?>>().Single(control => control.Name == "Edit_101_CustomField_103");
        var number = renderer.Components<RadzenNumeric<decimal?>>().Single(control => control.Name == "Edit_101_CustomField_102");
        check(boolean.Value == null && boolean.AllowClear && !date.ShowTime && date.DateFormat == "yyyy-MM-dd" && number.Value == 1.25m,
            "Rendered Boolean, Date, and Number WBS editors preserve empty Boolean and use date-only and decimal controls");
        await renderer.Dispatcher.InvokeAsync(() => renderer.Components<RadzenTextBox>()
            .Single(control => control.Name == "Edit_101_CustomField_101").ValueChanged.InvokeAsync("Changed"));
        await Call("SaveRow", row);
        check(service.SavedRequests.Count == 0 && renderer.TextContent().Contains("Approved is required"),
            "The WBS page blocks a missing required Boolean before persistence");
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await boolean.ValueChanged.InvokeAsync(false);
            await number.ValueChanged.InvokeAsync(4.25m);
            await date.ValueChanged.InvokeAsync(new DateTime(2026, 10, 2, 18, 30, 0));
            await renderer.Components<RadzenTextBox>().Single(control => control.Name == "Edit_101_CustomField_101").ValueChanged.InvokeAsync("Changed");
        });
        check(row.Phases[0].CustomColumns!.Single(field => field.Id == 104).Value == "" &&
              row.Phases[0].CustomColumns!.Single(field => field.Id == 102).Value == "1.25",
            "Editing all new custom types leaves the saved row isolated until Save");
        await Call("SaveRow", row);
        var saved = service.SavedRequests.Single().Phases.Single().Values.CustomValues;
        check(saved[101] == "Changed" && saved[102] == "4.25" && saved[103] == "2026-10-02" && saved[104] == "false" &&
              row.Phases[0].CustomColumns!.Single(field => field.Id == 104).Value == "false",
            "Saving rendered custom editors persists Text, Number, Date, and False with their correct representations");
    }
}
