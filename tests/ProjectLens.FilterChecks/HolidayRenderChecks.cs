using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using ProjectLens.Components.Features.Holiday.Components;
using ProjectLens.Components.Features.Holiday.Pages;
using ProjectLens.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

#pragma warning disable BL0006
internal static class HolidayRenderChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var service = new HolidayDemoService();
        service.Entries.Add(new(4, new(2027, 1, 1), "Next year", true, null));
        await using var provider = new ServiceCollection().AddLogging().AddRadzenComponents()
            .AddSingleton<IHolidayConfigurationService>(service).AddSingleton<IJSRuntime, HolidayTestJS>()
            .AddSingleton<NavigationManager, HolidayTestNavigation>().BuildServiceProvider();
        await using var renderer = new HolidayRenderer(provider);
        var page = await renderer.Dispatcher.InvokeAsync(renderer.RenderPage);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(string name) => (T)typeof(HolidayList).GetField(name, flags)!.GetValue(page)!;
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var value = typeof(HolidayList).GetMethod(name, flags)!.Invoke(page, args);
            if (value is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        check(!Field<bool>("loading") && Field<int>("year") == 2026 && renderer.Components<RadzenDataGrid<HolidayEntry>>().Count == 1,
            "Holiday list loads inside the actual component and uses the user's local year");
        var grid = renderer.Components<RadzenDataGrid<HolidayEntry>>().Single();
        check(grid.Data.Count() == 3 && grid.AllowSorting && grid.AllowPaging && grid.PageSize == 10, "Holiday list supports sorting and paging");
        var yearDropdown = renderer.Components<RadzenDropDown<int>>().Single(d => d.Name == "HolidayYearFilter");
        var showDropdown = renderer.Components<RadzenDropDown<string>>().Single(d => d.Name == "HolidayShowFilter");
        await renderer.Dispatcher.InvokeAsync(() => yearDropdown.ValueChanged.InvokeAsync(2027));
        check(grid.Data.Count() == 1 && grid.Data.Single().Date.Year == 2027, "Selecting a Radzen year option updates the actual holiday grid");
        await renderer.Dispatcher.InvokeAsync(() => yearDropdown.ValueChanged.InvokeAsync(0));
        check(grid.Data.Count() == 4, "The Radzen All years option includes records across calendar years");
        grid.PageSize = 1;
        await renderer.Dispatcher.InvokeAsync(() => grid.OrderByDescending("Name"));
        var exportSnapshot = await renderer.Dispatcher.InvokeAsync(() =>
            (List<HolidayEntry>)typeof(HolidayList).GetMethod("CaptureFilteredExport", flags)!.Invoke(page, null)!);
        check(exportSnapshot.Count == 4 && exportSnapshot.Select(r => r.Name).SequenceEqual(grid.Data.OrderByDescending(r => r.Name).Select(r => r.Name)),
            "Filtered holiday export includes every page and follows the current descending grid sort");
        grid.PageSize = 10;
        await renderer.Dispatcher.InvokeAsync(() => yearDropdown.ValueChanged.InvokeAsync(2026));
        typeof(HolidayList).GetField("search", flags)!.SetValue(page, "MYANMAR");
        await Call("ResetPaging");
        check(grid.Data.Count() == 1 && grid.Data.Single().Name == "New Year Holiday", "Holiday search matches descriptions without case sensitivity");
        typeof(HolidayList).GetField("search", flags)!.SetValue(page, "");
        await renderer.Dispatcher.InvokeAsync(() => showDropdown.ValueChanged.InvokeAsync("working"));
        check(grid.Data.Count() == 1 && !grid.Data.Single().IsNonWorkingDay, "Holiday flag 0 filter works");
        await Call("Add");
        check(renderer.Components<HolidayEditor>().Single().Original == null, "Holiday Add opens the reusable editor dialog");
        var editor = renderer.Components<HolidayEditor>().Single();
        var datePicker = renderer.Components<RadzenDatePicker<DateTime?>>().Single();
        var workingSwitch = renderer.Components<RadzenSwitch>().Single();
        var editModel = (ProjectLens.Components.Features.Holiday.Models.HolidayEditModel)typeof(HolidayEditor).GetField("model", flags)!.GetValue(editor)!;
        await renderer.Dispatcher.InvokeAsync(() => datePicker.ValueChanged.InvokeAsync(new DateTime(2026, 12, 25)));
        await renderer.Dispatcher.InvokeAsync(() => workingSwitch.ValueChanged.InvokeAsync(false));
        check(editModel.Date == new DateTime(2026, 12, 25) && !editModel.IsNonWorkingDay,
            "Radzen calendar and switch update the actual Holiday edit model");
        await renderer.Dispatcher.InvokeAsync(() => datePicker.ValueChanged.InvokeAsync(null));
        var validation = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        System.ComponentModel.DataAnnotations.Validator.TryValidateObject(editModel, new(editModel), validation, true);
        check(editModel.Date == null && validation.Any(v => v.MemberNames.Contains("Date")),
            "Clearing the Radzen calendar preserves required-date validation");
        await Call("CloseEditor");
        var original = service.Entries[0];
        await Call("Edit", original);
        check(renderer.Components<HolidayEditor>().Single().Original == original, "Holiday Edit passes the original snapshot into the dialog");
        await Call("CloseEditor");
        await Call("ConfirmDelete", original); await Call("CloseDelete");
        check(service.DeleteCalls == 0 && Field<HolidayEntry?>("deleting") == null, "Cancelling the Holiday delete dialog performs no writes");
        await Call("ConfirmDelete", original); await Call("Delete");
        check(service.DeleteCalls == 1 && service.Entries.Count == 3 && Field<HolidayEntry?>("deleting") == null, "Holiday delete removes the exact reviewed record and reloads the list");
        typeof(HolidayList).GetField("year", flags)!.SetValue(page, 0);
        typeof(HolidayList).GetField("filter", flags)!.SetValue(page, "all");
        await Call("ResetPaging");
        check(grid.Data.Count() == 3, "Holiday all-years filter remains usable after a delete");
        check(renderer.Components<HolidayImport>().Count == 1, "Holiday import view remains mounted across view changes");
    }
    private sealed class HolidayRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        private int root;
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
        protected override void HandleException(Exception ex) => throw new InvalidOperationException("Holiday rendering failed", ex);
        public async Task<HolidayList> RenderPage()
        { var page = (HolidayList)InstantiateComponent(typeof(HolidayList)); root = AssignRootComponentId(page); await RenderRootComponentAsync(root, ParameterView.Empty); return page; }
        public List<T> Components<T>() where T : IComponent
        {
            var result = new List<T>();
            void Visit(int id)
            {
                var frames = GetCurrentRenderTreeFrames(id);
                for (var i = 0; i < frames.Count; i++) if (frames.Array[i].FrameType == RenderTreeFrameType.Component)
                { if (frames.Array[i].Component is T match) result.Add(match); Visit(frames.Array[i].ComponentId); }
            }
            Visit(root); return result;
        }
    }
}
internal sealed class HolidayTestJS : IJSRuntime, IJSObjectReference
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(
        identifier == "projectLensUi.getLocalDate" ? (T)(object)"2026-10-05" : identifier == "import" ? (T)(object)this : default!);
    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
internal sealed class HolidayTestNavigation : NavigationManager
{
    public HolidayTestNavigation() => Initialize("http://localhost/", "http://localhost/holidays");
    protected override void NavigateToCore(string uri, bool forceLoad) { }
}
// Test/preview data only; production uses the authorized repository-backed service.
internal sealed class HolidayDemoService : IHolidayConfigurationService
{
    public List<HolidayEntry> Entries = [new(1, new(2026, 1, 1), "New Year Holiday", true, "Myanmar public holiday"),
        new(2, new(2026, 4, 13), "Thingyan", true, "Water festival"), new(3, new(2026, 10, 6), "Office event", false, "Working day; no exclusion")];
    public int DeleteCalls;
    public Task<List<HolidayEntry>> GetAllAsync() => Task.FromResult(Entries.ToList());
    public Task<HolidayEntry> SaveAsync(HolidayValues values, HolidayEntry? original)
    {
        values = HolidayRules.Normalize(values);
        var errors = HolidayRules.Validate(values);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
        if (Entries.Any(r => r.Date.Date == values.Date && r.Id != original?.Id)) throw new InvalidOperationException("A calendar entry already exists for this date.");
        var entry = new HolidayEntry(original?.Id ?? Entries.Select(r => r.Id).DefaultIfEmpty().Max() + 1, values.Date!.Value, values.Name!, values.IsNonWorkingDay!.Value, values.Description);
        if (original != null) Entries.Remove(original);
        Entries.Add(entry); return Task.FromResult(entry);
    }
    public Task DeleteAsync(HolidayEntry original) { DeleteCalls++; Entries.Remove(original); return Task.CompletedTask; }
    public Task<HolidayImportPreview> PreviewAsync(IReadOnlyList<HolidayImportRow> rows, bool updateExisting) => Task.FromResult(HolidayRules.Preview(rows, Entries, updateExisting));
    public async Task<HolidayImportResult> ImportAsync(HolidayImportPreview preview)
    {
        HolidayRules.EnsurePreviewUnchanged(preview, HolidayRules.Preview(preview.Rows.Select(r => r.Source).ToArray(), Entries, preview.UpdateExisting));
        foreach (var row in preview.Rows.Where(r => r.Action is HolidayImportAction.New or HolidayImportAction.Update)) await SaveAsync(row.Source.Values, row.Original);
        return new(preview.Created, preview.Updated, preview.Skipped);
    }
}
