using Microsoft.JSInterop;
using ProjectLens.Services;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.Holiday.Pages;

public partial class HolidayList
{
    private bool exporting;
    private string? exportError;

    private List<HolidayEntry> CaptureFilteredExport()
    {
        // Apply the grid's ordering to every matching row, without its page limit.
        var orderBy = grid?.Query.OrderBy;
        return QueryableExtension.OrderBy(Filtered.AsQueryable(),
            string.IsNullOrWhiteSpace(orderBy) ? "Date asc, Id asc" : orderBy + ", Id asc").ToList();
    }

    private async Task Export(RadzenSplitButtonItem? item)
    {
        if (loading || exporting || error != null || entries.Count == 0) return;
        var filtered = item?.Value == "xlsx-filtered";
        if (!filtered && item?.Value != "xlsx") return;
        var snapshot = filtered ? CaptureFilteredExport() : null;
        if (filtered && snapshot!.Count == 0) return;
        exporting = true; exportError = null;
        try
        {
            var rows = snapshot ?? (await Service.GetAllAsync()).OrderBy(row => row.Date).ThenBy(row => row.Id).ToList();
            var bytes = await Task.Run(() => HolidayExcel.Export(rows));
            using var stream = new MemoryStream(bytes);
            using var reference = new DotNetStreamReference(stream);
            await JS.InvokeVoidAsync("projectLensUi.downloadExcel",
                $"Holidays_{(filtered ? "Filtered" : "All")}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx", reference);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Holiday Excel export failed");
            exportError = "The holiday export could not be downloaded. Please try again.";
        }
        finally { exporting = false; }
    }
}
