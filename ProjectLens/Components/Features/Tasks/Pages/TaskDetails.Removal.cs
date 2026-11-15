using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;
using Radzen;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private WBSGridRowDTO? removingRow;
    private bool isReloadingAfterRemoval;
    private bool IsRemovingRow => removingRow != null || isBulkDeleting;
    private bool HasPendingGridOperation => HasPendingEdit || IsRemovingRow || isLocatingTask;

    private async Task RemoveRow(WBSGridRowDTO row)
    {
        if (IsEditUnavailable || isPageLoading || DialogService == null || wbsGrid == null ||
            projectId <= 0 || row.TaskId <= 0 || allWBSTasks?.Contains(row) != true) return;
        CloseActionTooltip();
        var removalProjectId = projectId;
        var removalTaskId = row.TaskId;
        var taskName = row.Phases.FirstOrDefault(p => p.HasTaskDetail)?.TaskName;
        if (string.IsNullOrWhiteSpace(taskName)) taskName = $"Task {removalTaskId}";
        var projectName = allProjects.FirstOrDefault(p => p.Id == removalProjectId)?.Name ?? $"Project {removalProjectId}";
        removingRow = row;
        try
        {
            if (!await CheckTaskPermissionAsync(removalProjectId, "tasks.delete")) return;
            if (!await RefreshRowAccessAsync(row)) return;
            if (!CanDeleteTaskRow(row)) { NotifyTaskOwnershipDenied(); return; }
            var confirmed = await DialogService.Confirm(
                builder =>
                {
                    builder.OpenElement(0, "p");
                    builder.AddContent(1, "Remove ");
                    builder.OpenElement(2, "strong");
                    builder.AddContent(3, taskName);
                    builder.CloseElement();
                    builder.AddContent(4, " from ");
                    builder.OpenElement(5, "strong");
                    builder.AddContent(6, projectName);
                    builder.CloseElement();
                    builder.AddContent(7, "?");
                    builder.CloseElement();
                    builder.OpenElement(8, "p");
                    builder.AddContent(9, "All phase details and custom values for this task in this project will be permanently deleted. Other projects are unaffected.");
                    builder.CloseElement();
                },
                "Remove task", new ConfirmOptions { OkButtonText = "Remove", CancelButtonText = "Cancel", Width = "460px", CssClass = "wbs-remove-dialog pl-smoky-glass pl-glass-dialog pl-glass-dialog--danger", WrapperCssClass = "pl-glass-dialog-wrapper", CloseDialogOnOverlayClick = false });
            if (confirmed != true) return;
            var removed = await IWBSService.RemoveWBSRowAsync(removalProjectId, removalTaskId);
            InvalidateFilteredExport();
            RemoveSavedProgress(removalProjectId, removalTaskId);
            // Reflect the committed result even if the subsequent network refresh fails.
            if (allWBSTasks.Remove(row))
            {
                countMain = Math.Max(0, countMain - 1);
                count = Math.Max(0, count - 1);
            }
            NotifyTaskMessage(removed ? NotificationSeverity.Success : NotificationSeverity.Info,
                removed ? "Task removed" : "Task no longer available",
                removed ? "The task and its phase data were removed from this project." : "This task is no longer in this project. The grid will refresh.", 4000);

            isReloadingAfterRemoval = true;
            try
            {
                // Clamp the current page using the remaining filtered count.
                var lastPage = count == 0 ? 0 : (count - 1) / wbsGrid.PageSize;
                if (wbsGrid.CurrentPage > lastPage) await wbsGrid.GoToPage(lastPage, true);
                else await wbsGrid.Reload();
                // Other users may have removed additional rows since confirmation.
                lastPage = count == 0 ? 0 : (count - 1) / wbsGrid.PageSize;
                if (wbsGrid.CurrentPage > lastPage) await wbsGrid.GoToPage(lastPage, true);
            }
            catch (Exception ex)
            {
                ExportLogger.LogWarning(ex, "Task removal completed but grid refresh failed");
                NotifyTaskMessage(NotificationSeverity.Warning, "Refresh needed",
                    "The task is no longer in this project. Refresh the grid to load the latest data.", 5000);
            }
        }
        catch (WBSRowEditing.LinkedExternalReviewsException ex)
        {
            NotifyTaskMessage(NotificationSeverity.Warning, "Task deletion blocked", ex.Message, 5000);
        }
        catch (UnauthorizedAccessException ex)
        {
            if (await CheckTaskPermissionAsync(removalProjectId, "tasks.view"))
                NotifyTaskMessage(NotificationSeverity.Warning, "Access denied", ex.Message, 4000);
        }
        catch (Exception ex)
        {
            ExportLogger.LogError(ex, "Task removal failed for project {ProjectId}, task {TaskId}", removalProjectId, removalTaskId);
            NotifyTaskMessage(NotificationSeverity.Error, "Removal failed",
                "The task could not be removed. Refresh the grid and try again.", 5000);
        }
        finally
        {
            isReloadingAfterRemoval = false;
            removingRow = null;
        }
    }
}
