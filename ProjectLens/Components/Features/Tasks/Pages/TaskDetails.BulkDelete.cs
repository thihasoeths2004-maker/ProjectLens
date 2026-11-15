using Microsoft.AspNetCore.Components;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Components.Features.Tasks.Components;
using Radzen;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [Inject] private IWBSBulkDeleteService BulkDelete { get; set; } = default!;
    private int bulkDeleteProjectId;
    private bool hasTaskCustomValuesWhenGridEmpty;
    private bool isBulkDeleting;
    private bool CanShowBulkDelete => projectId > 0 && projectId == bulkDeleteProjectId && taskPermissions.View;
    private bool IsBulkDeleteDisabled => IsEditUnavailable || isPageLoading ||
        (countMain == 0 && !hasTaskCustomValuesWhenGridEmpty);

    private async Task LoadBulkDeleteAccessAsync(int targetProjectId)
    {
        bulkDeleteProjectId = 0;
        hasTaskCustomValuesWhenGridEmpty = false;
        try
        {
            if (await BulkDelete.CanDeleteAsync(targetProjectId) && projectId == targetProjectId)
                bulkDeleteProjectId = targetProjectId;
        }
        catch (Exception ex)
        {
            ExportLogger.LogWarning(ex, "Could not check bulk WBS deletion access for project {ProjectId}", targetProjectId);
        }
    }

    private async Task OpenBulkDeleteAsync()
    {
        if (!CanShowBulkDelete || IsBulkDeleteDisabled ||
            DialogService == null || wbsGrid == null) return;

        CloseActionTooltip();
        var targetProjectId = projectId;
        isBulkDeleting = true;
        try
        {
            var preview = await BulkDelete.PreviewAsync(targetProjectId);
            if (projectId != targetProjectId) return;
            if (preview.Tasks == 0)
            {
                hasTaskCustomValuesWhenGridEmpty = false;
                NotifyTaskMessage(NotificationSeverity.Info, "No WBS tasks", "This project has no WBS tasks to delete.", 4000);
                return;
            }

            var result = await DialogService.OpenAsync<WBSBulkDeleteDialog>("Delete all WBS tasks",
                new() { [nameof(WBSBulkDeleteDialog.Preview)] = preview }, new DialogOptions
                {
                    Width = "520px", AriaLabel = "Delete all WBS tasks", ShowClose = false, CloseDialogOnEsc = false,
                    CloseDialogOnOverlayClick = false, Draggable = false, Resizable = false,
                    CssClass = "pl-smoky-glass pl-glass-dialog pl-glass-dialog--danger",
                    WrapperCssClass = "pl-glass-dialog-wrapper"
                });
            if (result is not true || projectId != targetProjectId) return;

            InvalidateFilteredExport();
            ClearProgress();
            allWBSTasks = [];
            count = countMain = currentSkip = 0;
            hasTaskCustomValuesWhenGridEmpty = false;
            isReloadingAfterRemoval = true;
            try
            {
                if (wbsGrid.CurrentPage > 0) await wbsGrid.GoToPage(0, true);
                else await wbsGrid.Reload();
            }
            catch (Exception ex)
            {
                ExportLogger.LogWarning(ex, "Bulk WBS deletion completed but grid refresh failed for project {ProjectId}", targetProjectId);
                NotifyTaskMessage(NotificationSeverity.Warning, "Refresh needed", "Refresh WBS to load the latest project data.", 5000);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            if (projectId == targetProjectId) bulkDeleteProjectId = 0;
            NotifyTaskMessage(NotificationSeverity.Warning, "Access denied", ex.Message, 5000);
        }
        catch (Exception ex)
        {
            ExportLogger.LogError(ex, "Could not prepare WBS bulk deletion for project {ProjectId}", targetProjectId);
            NotifyTaskMessage(NotificationSeverity.Error, "Unable to open deletion", "Refresh WBS and try again.", 5000);
        }
        finally
        {
            isReloadingAfterRemoval = false;
            isBulkDeleting = false;
        }
    }
}
