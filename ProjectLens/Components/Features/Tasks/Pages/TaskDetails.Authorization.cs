using Microsoft.AspNetCore.Components;
using ProjectLens.Application.Interfaces.Services;
using Radzen;
using ProjectLens.Services;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [Inject] private ITaskAuthorization TaskAuthorization { get; set; } = default!;
    private TaskPermissionSet taskPermissions = TaskPermissionSet.None;
    private bool taskAccessDenied;

    private void OpenAccessibleTasks() => NavigationManager?.NavigateTo("/task-details", forceLoad: true);

    private void DenyTaskAccess()
    {
        taskReadError = null; reloadTaskMetadata = false;
        taskAccessDenied = true;
        taskPermissions = TaskPermissionSet.None;
        CancelPendingFilterReload();
        if (editingRow != null) wbsGrid?.CancelEditRow(editingRow);
        ClearEditState();
        allWBSTasks = [];
        allWBSPhases.Clear();
        allProjects.Clear();
        cachedPhaseColumns.Clear();
        selectedPhases = [];
        count = countMain = 0;
        InvalidateFilteredExport();
        ClearProgress();
    }

    private async Task<bool> CheckTaskPermissionAsync(int targetProjectId, string permissionKey)
    {
        TaskPermissionSet permissions;
        try { permissions = await TaskAuthorization.GetPermissionsAsync(targetProjectId); }
        catch (UnauthorizedAccessException) { if (targetProjectId == projectId) DenyTaskAccess(); return false; }
        catch (Exception ex)
        {
            if (targetProjectId != projectId) return false;
            BlockTaskWritesOnReadFailure(ex);
            ExportLogger?.LogWarning(ex, "Task permissions could not be checked for {ProjectId}", targetProjectId);
            NotifyTaskMessage(NotificationSeverity.Error, "Access check unavailable", UiFailure.Read(ex, "Task permissions"), 5000);
            return false;
        }
        // Discard permission results if the project changed while awaiting the database.
        if (targetProjectId != projectId) return false;
        taskPermissions = permissions;
        if (!permissions.View)
        {
            DenyTaskAccess();
            return false;
        }
        taskAccessDenied = false;
        var allowed = permissionKey switch
        {
            "tasks.view" => permissions.View,
            "tasks.progress.view" => permissions.Progress,
            "tasks.create" => permissions.Create,
            "tasks.edit" => permissions.Edit,
            "tasks.delete" => permissions.Delete,
            "tasks.export" => permissions.Export,
            _ => false
        };
        if (!allowed)
            NotifyTaskMessage(NotificationSeverity.Warning, "Access denied",
                "You do not have permission to perform this task action for the project's team.", 4000);
        return allowed;
    }

    private async Task AddTask()
    {
        if (BlockPendingEdit() || isPageLoading || isLoading || isExportInProgress || projectId <= 0) return;
        var creationProjectId = projectId;
        if (await CheckTaskPermissionAsync(creationProjectId, "tasks.create"))
            NavigationManager?.NavigateTo($"/projects/{creationProjectId}/tasks/create");
    }
}
