using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProjectLens.Services;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.Holiday.Pages;

public partial class HolidayList
{
    [Inject] public IHolidayConfigurationService Service { get; set; } = default!;
    [Inject] public IJSRuntime JS { get; set; } = default!;
    [Inject] public ILogger<HolidayList> Logger { get; set; } = default!;
    [Inject] public NotificationService NotificationService { get; set; } = default!;
    private List<HolidayEntry> entries = [];
    private RadzenDataGrid<HolidayEntry>? grid;
    private bool loading, importView, importInitialized, editorOpen, deletingBusy, batchOpen;
    private bool startupReady;
    private bool initialLoadReady;
    private HolidayEntry? editing, deleting;
    private string search = "";
    private bool eventsView;
    private int ViewCount => entries.Count(e => e.IsNonWorkingDay != eventsView);
    private int year = DateTime.Today.Year, localYear = DateTime.Today.Year;
    private string? error, message, deleteError;
    private sealed record FilterOption<T>(T Value, string Text);
    private IReadOnlyList<FilterOption<int>> YearOptions { get; set; } = [];
    private IReadOnlyList<HolidayEntry> Filtered { get; set; } = [];

    private void RefreshFiltered()
    {
        // Keep the grid's data reference stable during unrelated page updates.
        var term = search.Trim();
        Filtered = entries.Where(r => (year == 0 || r.Date.Year == year) &&
            r.IsNonWorkingDay != eventsView &&
            (term.Length == 0 || r.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             (r.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))).ToList();
    }

    private void RefreshYearOptions() => YearOptions = new[] { new FilterOption<int>(0, "All years") }
        .Concat(entries.Select(r => r.Date.Year).Append(localYear).Distinct().OrderDescending()
            .Select(value => new FilterOption<int>(value, value.ToString(System.Globalization.CultureInfo.InvariantCulture)))).ToArray();

    private void ShowImport()
    {
        // Mount on first use, then retain uploaded files and validation across tabs.
        importInitialized = importView = true;
    }
    private async Task ShowEntries(bool events)
    {
        eventsView = events;
        importView = false;
        await ResetPaging();
    }
    protected override async Task OnInitializedAsync()
    {
        try { await Load(); }
        finally { initialLoadReady = true; }
    }
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try
        {
            var date = await JS.InvokeAsync<string>("projectLensUi.getLocalDate");
            if (DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var today) && today.Year != localYear)
            { year = localYear = today.Year; RefreshYearOptions(); RefreshFiltered(); }
        }
        catch (JSDisconnectedException) { }
        catch (JSException ex) { Logger.LogWarning(ex, "Could not resolve the local calendar year; using the server year"); }
        finally { startupReady = true; StateHasChanged(); }
    }
    private async Task ResetPaging()
    {
        RefreshFiltered();
        if (grid != null) await grid.FirstPage(true);
    }
    private async Task ClearFilters()
    {
        search = ""; year = 0;
        await ResetPaging();
    }
    private async Task Load()
    {
        if (loading) return;
        loading = true; error = null;
        try { entries = await Service.GetAllAsync(); }
        catch (UnauthorizedAccessException ex) { error = ex.Message; }
        catch (Exception ex) { Logger.LogError(ex, "Could not load holidays"); error = "Events could not be loaded. Use Refresh to try again."; }
        finally { loading = false; RefreshYearOptions(); RefreshFiltered(); }
    }
    private void Add() => batchOpen = true;
    private void CloseBatch() => batchOpen = false;
    private void Edit(HolidayEntry row) { editing = row; editorOpen = true; }
    private void CloseEditor() => editorOpen = false;
    private async Task Saved(HolidayEntry row)
    {
        editorOpen = false;
        message = null;
        NotificationService.Notify(new NotificationMessage
        {
            Severity = NotificationSeverity.Success,
            Summary = "Event saved",
            Detail = $"{row.Name} was saved.",
            Duration = 6000,
            Style = "--pl-smoky-message: 1"
        });
        year = row.Date.Year; search = ""; eventsView = !row.IsNonWorkingDay; importView = false;
        await Load(); await ResetPaging();
    }
    private async Task Imported(HolidayImportResult result)
    {
        message = null;
        NotificationService.Notify(new NotificationMessage
        {
            Severity = NotificationSeverity.Success,
            Summary = "Import complete",
            Detail = $"{result.Created} created · {result.Updated} updated · {result.Skipped} skipped.",
            Duration = 6000,
            Style = "--pl-smoky-message: 1"
        });
        await Load();
    }
    private async Task BatchSaved(HolidayImportResult result)
    {
        batchOpen = false; message = null;
        NotificationService.Notify(new NotificationMessage
        {
            Severity = NotificationSeverity.Success,
            Summary = "Events saved",
            Detail = $"{result.Created} dates added" + (result.Skipped > 0 ? $" · {result.Skipped} existing dates kept." : "."),
            Duration = 6000,
            Style = "--pl-smoky-message: 1"
        });
        year = 0; search = ""; importView = false;
        await Load(); await ResetPaging();
    }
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
        catch (Exception ex) { Logger.LogError(ex, "Could not delete holiday"); deleteError = "The event could not be deleted. Try again or refresh the list."; }
        finally { deletingBusy = false; }
    }
}
