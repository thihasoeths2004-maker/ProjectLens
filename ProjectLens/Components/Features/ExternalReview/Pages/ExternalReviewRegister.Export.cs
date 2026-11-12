using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProjectLens.Services;

namespace ProjectLens.Components.Features.ExternalReview.Pages;

public partial class ExternalReviewRegister
{
    [Inject] private IJSRuntime ExportJs { get; set; } = default!;
    private bool exporting;
    private bool ExportUnavailable => Busy || !permissions.View || activeFilter == null || count == 0 ||
        error != null || searchCancellation != null || exporting;

    private async Task ExportExcel()
    {
        if (ExportUnavailable) return;
        CloseActionTooltip();
        // Snapshot applied dates/filters, never the pending date draft or the visible page.
        var filter = activeFilter! with { Drill = drill };
        var cancellationToken = lifetime.Token;
        exporting = true;
        try
        {
            var data = await Service.GetExportAsync(filter, cancellationToken);
            using var stream = await Task.Run(() => ExternalReviewExcelExporter.CreateWorkbook(data, cancellationToken), cancellationToken);
            // Access may have been revoked while the workbook was being generated.
            foreach (var id in data.Rows.Select(r => r.ProjectId).Distinct())
                if (!(await Service.GetPermissionsAsync(id, cancellationToken)).View)
                    throw new UnauthorizedAccessException("Review access changed. Refresh the page before exporting again.");
            if (filter.Lifecycle.HasValue || filter.Scope.HasValue)
            {
                var allowed = await Service.GetAccessAsync(cancellationToken, filter.Lifecycle, filter.Scope);
                if (data.Rows.Any(r => !allowed.Projects.Any(p => p.Id == r.ProjectId)))
                    throw new UnauthorizedAccessException("Project lifecycle changed. Refresh before exporting again.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            using var reference = new DotNetStreamReference(stream);
            await ExportJs.InvokeVoidAsync("projectLensUi.downloadExcel", cancellationToken, ExternalReviewExcelExporter.FileName(data), reference);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed) ShowFailure(ex, "Excel export failed"); }
        finally { exporting = false; }
    }
}
