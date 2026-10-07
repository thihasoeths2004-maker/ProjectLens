using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProjectLens.Services;
using ProjectLens.Shared.DTOs;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.Holiday.Pages;

public partial class HolidayList
{
    [Inject] public IHolidayConfigurationService Service { get; set; } = default!;
    [Inject] public IJSRuntime JS { get; set; } = default!;
    [Inject] public ILogger<HolidayList> Logger { get; set; } = default!;
    private List<HolidayEntry> entries = [];
    private RadzenDataGrid<HolidayEntry>? grid;
    private bool loading, importView, editorOpen, deletingBusy;
    private HolidayEntry? editing, deleting;
    private string search = "", filter = "all";
    private int year = DateTime.Today.Year, localYear = DateTime.Today.Year;
    private string? error, message, deleteError;
    private IEnumerable<int> Years => entries.Select(r => r.Date.Year).Append(localYear).Distinct().OrderDescending();
    private sealed record FilterOption<T>(T Value, string Text);
    private IEnumerable<FilterOption<int>> YearOptions => new[] { new FilterOption<int>(0, "All years") }
        .Concat(Years.Select(value => new FilterOption<int>(value, value.ToString(System.Globalization.CultureInfo.InvariantCulture))));
    private static readonly FilterOption<string>[] ShowOptions =
        [new("all", "All entries"), new("nonworking", "Non-working days"), new("working", "Not excluded")];
    private IEnumerable<HolidayEntry> Filtered => entries.Where(r => (year == 0 || r.Date.Year == year) &&
        (filter == "all" || r.IsNonWorkingDay == (filter == "nonworking")) &&
        (string.IsNullOrWhiteSpace(search) || r.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) ||
         (r.Description?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) ?? false)));
    protected override Task OnInitializedAsync() => Load();
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try
        {
            var date = await JS.InvokeAsync<string>("projectLensUi.getLocalDate");
            if (DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var today))
            { year = localYear = today.Year; StateHasChanged(); }
        }
        catch (JSDisconnectedException) { }
    }
    private async Task ResetPaging() { if (grid != null) await grid.FirstPage(true); }
    private async Task ClearFilters()
    {
        search = ""; year = 0; filter = "all";
        await ResetPaging();
    }
    private async Task Load()
    {
        if (loading) return;
        loading = true; error = null;
        try { entries = await Service.GetAllAsync(); }
        catch (UnauthorizedAccessException ex) { error = ex.Message; }
        catch (Exception ex) { Logger.LogError(ex, "Could not load holidays"); error = "Holidays could not be loaded. Use Refresh to try again."; }
        finally { loading = false; }
    }
    private void Add() { editing = null; editorOpen = true; }
    private void Edit(HolidayEntry row) { editing = row; editorOpen = true; }
    private void CloseEditor() => editorOpen = false;
    private async Task Saved(HolidayEntry row)
    {
        editorOpen = false;
        message = $"{row.Name} was saved.";
        year = row.Date.Year; search = ""; filter = "all"; importView = false;
        await Load(); await ResetPaging();
    }
    private async Task Imported(HolidayImportResult result)
    { message = $"Import complete: {result.Created} created, {result.Updated} updated, {result.Skipped} skipped."; await Load(); }
    private void ConfirmDelete(HolidayEntry row) { deleting = row; deleteError = null; }
    private void CloseDelete() { if (!deletingBusy) deleting = null; }
    private async Task Delete()
    {
        if (deleting == null || deletingBusy) return;
        deletingBusy = true; deleteError = null;
        try
        {
            await Service.DeleteAsync(deleting);
            message = $"{deleting.Name} was deleted."; deleting = null;
            await Load(); await ResetPaging();
        }
        catch (InvalidOperationException ex) { deleteError = ex.Message; }
        catch (UnauthorizedAccessException ex) { deleteError = ex.Message; }
        catch (Exception ex) { Logger.LogError(ex, "Could not delete holiday"); deleteError = "The holiday could not be deleted. Try again or refresh the list."; }
        finally { deletingBusy = false; }
    }
}
