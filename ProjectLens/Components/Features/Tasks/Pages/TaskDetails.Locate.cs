using Microsoft.JSInterop;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Shared.DTOs;
using Radzen;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private bool isLocatingTask;
    private bool locatePageDisposed;
    private bool focusLocatedTask;
    private GridLocateTarget? pendingGridLocate;
    private sealed record GridLocateTarget(int ProjectId, int TaskId, int ProjectPhaseId, string TaskName, string PhaseName);

    private Task<WBSGridLocateResult> LocateProgressTaskAsync(WBSGridLocateRequest request, CancellationToken cancellation) =>
        LocateGridTaskAsync(request, cancellation, requireProgress: true);

    private async Task<WBSGridLocateResult> LocateGridTaskAsync(WBSGridLocateRequest request, CancellationToken cancellation, bool requireProgress)
    {
        if (cancellation.IsCancellationRequested) return new(false);
        if (locatePageDisposed || request.ProjectId != projectId || projectId <= 0 || wbsGrid == null)
            return new(false, "Select this task's project and try again.");
        if (HasPendingEdit) return new(false, "Save or cancel the current row edits before locating a task.");
        if (isLocatingTask || IsRemovingRow || isLoading || isPageLoading || isExportInProgress || filterDebounceCts != null)
            return new(false, "Wait for the current grid operation to finish, then try Locate again.");

        isLocatingTask = true;
        try
        {
            await InvokeAsync(StateHasChanged);
            if (!await CheckTaskPermissionAsync(request.ProjectId, requireProgress ? "tasks.progress.view" : "tasks.view"))
                return new(false, requireProgress ? "You no longer have access to project progress." : "You no longer have access to this project's tasks.");
            cancellation.ThrowIfCancellationRequested();
            if (locatePageDisposed || projectId != request.ProjectId) return new(false, "The selected project changed. Try again.");

            // Reload through the existing filtering/sorting pipeline, so stale lists cannot
            // locate a deleted task or choose a page using an obsolete sort position.
            await wbsGrid.Reload();
            cancellation.ThrowIfCancellationRequested();
            if (!LocateDataReady(request.ProjectId, requireProgress)) return new(false, "The grid could not be refreshed. Please try again.");

            for (var attempt = 0; attempt < 3; attempt++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (locatePageDisposed || !LocateDataReady(request.ProjectId, requireProgress))
                    return new(false, "The grid changed. Refresh and try Locate again.");
                WBSPhaseDTO? phase = null;
                var taskName = string.Empty;
                if (requireProgress)
                {
                    var task = progressSummary!.Tasks.FirstOrDefault(t => t.TaskId == request.TaskId);
                    if (task == null) return new(false, "This task is no longer in the selected project. Refresh the progress list.");
                    phase = WBSGridLocatePlanner.Phase(task, allWBSPhases, selectedPhases, request);
                    taskName = task.TaskName;
                }
                else if (request.ProjectPhaseId is int phaseId)
                {
                    var detail = filteredExportRows!.FirstOrDefault(row => row.TaskId == request.TaskId)?.Phases
                        .FirstOrDefault(entry => entry.HasTaskDetail && entry.ProjectPhaseId == phaseId);
                    if (detail != null)
                    {
                        phase = allWBSPhases.FirstOrDefault(entry => entry.ProjectPhaseId == phaseId);
                        taskName = detail.TaskName ?? string.Empty;
                    }
                }

                if (phase?.ProjectPhaseId == null)
                    return new(false, "This task's phase is no longer available in the selected project.");

                var index = filteredExportRows!.FindIndex(row => row.TaskId == request.TaskId);
                if (index < 0)
                {
                    if (!request.ClearFilters)
                        return new(false, "This task is hidden by the grid filters. Clear filters to locate it.", true);
                    ResetGridFilterValues();
                    await wbsGrid.GoToPage(0, true);
                    continue;
                }

                var page = index / Math.Max(1, wbsGrid.PageSize);
                if (wbsGrid.CurrentPage != page || allWBSTasks?.Any(row => row.TaskId == request.TaskId) != true)
                {
                    await wbsGrid.GoToPage(page, true);
                    continue;
                }

                // Add the destination phase; retain all other visible phase groups.
                PhaseSetting(selectedPhases.Append(phase.PhaseId).Distinct().ToArray());
                pendingGridLocate = new(request.ProjectId, request.TaskId, phase.ProjectPhaseId.Value, taskName, phase.Name);
                return new(true);
            }
            return new(false, "The task's position changed while locating it. Please try again.");
        }
        catch (OperationCanceledException) { return new(false); }
        catch (UnauthorizedAccessException) { return new(false, "You no longer have access to this project's tasks."); }
        catch (Exception ex)
        {
            ExportLogger.LogWarning(ex, "Unable to locate task {TaskId} in project {ProjectId}", request.TaskId, request.ProjectId);
            return new(false, "Unable to locate this task. Refresh the grid and try again.");
        }
        finally
        {
            isLocatingTask = false;
            if (!locatePageDisposed) await InvokeAsync(StateHasChanged);
        }
    }

    private bool LocateDataReady(int targetProjectId, bool requireProgress = true) =>
        projectId == targetProjectId && taskPermissions.View &&
        filteredExportProjectId == targetProjectId && filteredExportRows != null &&
        (!requireProgress || (taskPermissions.Progress && !progressNeedsRefresh &&
            progressProjectId == targetProjectId && progressSummary != null));

    private Task ProgressTaskLocatedAsync()
    {
        focusLocatedTask = true;
        return InvokeAsync(StateHasChanged);
    }

    private async Task FocusLocatedGridTaskAsync()
    {
        if (!focusLocatedTask || pendingGridLocate == null || isLoading || isPageLoading || JSRuntime == null) return;
        focusLocatedTask = false;
        var target = pendingGridLocate;
        pendingGridLocate = null;
        if (locatePageDisposed || projectId != target.ProjectId || !taskPermissions.View || HasPendingEdit) return;
        try
        {
            var focused = await JSRuntime.InvokeAsync<bool>("projectLensUi.locateWbsGridTask",
                "wbs-task-grid", target.ProjectId, target.TaskId, target.ProjectPhaseId);
            if (!focused && !locatePageDisposed)
                NotifyTaskMessage(NotificationSeverity.Info, "Task located", "The task is on the current page. Please scroll to its phase column.", 4000);
        }
        catch (JSDisconnectedException) { }
        catch (JSException)
        {
            if (!locatePageDisposed) NotifyTaskMessage(NotificationSeverity.Info, "Task located", "Refresh the page to enable automatic grid focus.", 4000);
        }
    }
}
