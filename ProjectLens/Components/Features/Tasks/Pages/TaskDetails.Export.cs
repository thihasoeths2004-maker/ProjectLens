using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProjectLens.Services;
using ProjectLens.Shared.DTOs;
using Radzen;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [Inject] private ILogger<TaskDetails> ExportLogger { get; set; } = default!;
    private List<WBSGridRowDTO>? filteredExportRows;
    private int filteredExportProjectId;
    private bool IsFilteredExportUnavailable => HasPendingGridOperation || isExportInProgress || isLoading || isPageLoading ||
        filterDebounceCts != null || filteredExportProjectId != projectId || filteredExportRows?.Count is not > 0 ||
        !selectedPhases.Any() || !allWBSPhases.Any(phase => phase.Status);

    private void InvalidateFilteredExport()
    {
        filteredExportRows = null;
        filteredExportProjectId = 0;
    }

    private WBSGridDataDTO CaptureFilteredExport() => new()
    {
        Rows = filteredExportRows!.Select(row => row.Clone()).ToList(),
        Phases = allWBSPhases.Where(phase => phase.Status).Select(phase => new WBSPhaseDTO
        {
            PhaseId = phase.PhaseId, ProjectPhaseId = phase.ProjectPhaseId, Name = phase.Name, Status = phase.Status,
            CustomColumns = phase.CustomColumns.Select(field => field.Clone()).ToList()
        }).ToList()
    };

    private async Task ExportClick(RadzenSplitButtonItem? item)
    {
        var currentUser = (await AuthenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (!int.TryParse(currentUser.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var currentStaffId) ||
            !await PermissionService.HasPermissionAsync(currentStaffId, "tasks.export", projectId > 0 ? allProjects.FirstOrDefault(p => p.Id == projectId)?.TeamId : null))
        {
            NotifyTaskMessage(NotificationSeverity.Warning, "Export unavailable", "You do not have permission to export tasks for this team.", 4500);
            return;
        }
        if (BlockPendingEdit() || isExportInProgress || isLoading || isPageLoading) return;
        var filtered = string.Equals(item?.Value, "xlsx-filtered", StringComparison.OrdinalIgnoreCase);
        if (!filtered && !string.Equals(item?.Value, "xlsx", StringComparison.OrdinalIgnoreCase)) return;
        if (projectId <= 0 || JSRuntime == null) return;
        if (filtered && IsFilteredExportUnavailable)
        {
            NotifyTaskMessage(NotificationSeverity.Info, "Filtered export unavailable",
                "Finish loading the filters and select a visible phase with matching rows. Refresh the grid if its latest load failed.", 5000);
            return;
        }

        // Capture the selection; subsequent grid changes cannot change this export.
        var exportProjectId = projectId;
        var projectName = allProjects.FirstOrDefault(p => p.Id == exportProjectId)?.Name
            ?? $"Project {exportProjectId}";
        var fileName = WBSExcelExporter.FileName(projectName, exportProjectId, DateTime.Now, filtered);
        isExportInProgress = true;
        try
        {
            // Snapshot before yielding: phase selection or a refresh may change while downloading.
            var snapshot = filtered ? CaptureFilteredExport() : null;
            await InvokeAsync(StateHasChanged);
            var data = snapshot ?? await IWBSService.GetWBSGridDataAsync(exportProjectId);
            using var stream = await Task.Run(() => WBSExcelExporter.CreateWorkbook(data, projectName, preserveRowOrder: filtered));
            using var streamReference = new DotNetStreamReference(stream);
            await JSRuntime.InvokeVoidAsync("projectLensUi.downloadExcel", fileName, streamReference);
        }
        catch (Exception ex)
        {
            ExportLogger.LogError(ex, "Excel export failed for project {ProjectId}", exportProjectId);
            NotifyTaskMessage(NotificationSeverity.Error, "Excel export failed",
                "The Excel file could not be downloaded. Please try again.", 5000);
        }
        finally
        {
            isExportInProgress = false;
            await InvokeAsync(StateHasChanged);
        }
    }
}
