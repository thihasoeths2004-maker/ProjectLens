using Microsoft.JSInterop;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Shared.DTOs;
using Radzen;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private bool taskProfileOpen;
    private int? restoreTaskProfileFocus;
    private int restoreTaskProfileProjectId;
    private bool IsTaskProfileUnavailable => taskProfileOpen || locatePageDisposed || isStartingEdit || isSavingRow ||
        IsRemovingRow || isLocatingTask || isLoading || isPageLoading || isExportInProgress || filterDebounceCts != null;

    private async Task OpenTaskProfileAsync(WBSGridRowDTO row)
    {
        if (IsTaskProfileUnavailable || DialogService == null || projectId <= 0 || row.TaskId <= 0 ||
            allWBSTasks?.Any(saved => ReferenceEquals(saved, row)) != true) return;
        var profileProjectId = projectId;
        taskProfileOpen = true;
        var opened = false;
        CloseActionTooltip();
        try
        {
            // No profile-specific permission or role. Recheck the same project
            // access already required to read its task grid.
            if (!await CheckTaskPermissionAsync(profileProjectId, "tasks.view") || locatePageDisposed || projectId != profileProjectId) return;
            if (allWBSTasks?.Any(saved => ReferenceEquals(saved, row)) != true || progressProjectId != profileProjectId || progressNeedsRefresh)
            {
                NotifyTaskMessage(NotificationSeverity.Info, "Profile unavailable", "Refresh the grid to load the latest saved task values.", 4000);
                return;
            }
            var savedRow = ReferenceEquals(row, editingRow) && originalSnapshot != null ? originalSnapshot : row;
            var refreshedProgress = await RefreshProgressDateAsync();
            if (refreshedProgress == null || locatePageDisposed || projectId != profileProjectId) return;
            var profile = WBSTaskProfileSnapshot.Create(profileProjectId,
                allProjects.FirstOrDefault(p => p.Id == profileProjectId)?.Name ?? "Selected project", savedRow,
                allWBSPhases, refreshedProgress.AsOfDate);
            if (profile == null)
            {
                NotifyTaskMessage(NotificationSeverity.Info, "Profile unavailable", "This task has no saved phase details in the selected project.", 4000);
                return;
            }
            opened = true;
            await DialogService.OpenSideAsync<WBSTaskProfile>("Task profile", new Dictionary<string, object?>
            {
                [nameof(WBSTaskProfile.Profile)] = profile, [nameof(WBSTaskProfile.HasUnsavedEdits)] = HasPendingEdit
            }, new SideDialogOptions
            {
                Position = DialogPosition.Right, Width = "540px", Height = "calc(100dvh - 32px)",
                Style = "top:16px;right:16px",
                CssClass = "wbs-task-profile-dialog pl-smoky-glass pl-glass-dialog pl-glass-dialog--frosted",
                WrapperCssClass = "wbs-task-profile-wrapper pl-glass-dialog-wrapper",
                ShowMask = true, CloseDialogOnOverlayClick = true, AutoFocusFirstElement = false,
                ShowTitle = false, ShowClose = false, AriaLabel = "Task profile", Resizable = false
            });
        }
        catch (JSDisconnectedException) { }
        catch (Exception ex)
        {
            ExportLogger.LogWarning(ex, "Unable to open task profile {TaskId} in project {ProjectId}", row.TaskId, profileProjectId);
            if (!locatePageDisposed) NotifyTaskMessage(NotificationSeverity.Warning, "Profile unavailable", "Unable to open this task profile. Please try again.", 4000);
        }
        finally
        {
            taskProfileOpen = false;
            if (!locatePageDisposed)
            {
                if (opened && projectId == profileProjectId)
                {
                    restoreTaskProfileFocus = row.TaskId;
                    restoreTaskProfileProjectId = profileProjectId;
                }
                await InvokeAsync(StateHasChanged);
            }
        }
    }

    private async Task RestoreTaskProfileFocusAsync()
    {
        if (restoreTaskProfileFocus is not int taskId || taskProfileOpen || locatePageDisposed || isLoading || isPageLoading || JSRuntime == null) return;
        restoreTaskProfileFocus = null;
        if (projectId != restoreTaskProfileProjectId || !taskPermissions.View) return;
        try { await JSRuntime.InvokeVoidAsync("projectLensUi.focusWbsTaskProfileButton", "wbs-task-grid", restoreTaskProfileProjectId, taskId); }
        catch (JSDisconnectedException) { }
        catch (JSException) { }
    }
}
