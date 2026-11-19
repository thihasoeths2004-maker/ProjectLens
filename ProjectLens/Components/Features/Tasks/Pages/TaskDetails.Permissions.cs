using ProjectLens.Application.Interfaces.Services;
using Microsoft.AspNetCore.Components;
using Radzen;
using ProjectLens.Services;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private bool canCreateTasks => taskPermissions.Create;
    private bool canEditTasks => taskPermissions.Edit;
    private bool canDeleteTasks => taskPermissions.Delete;
    private bool canExportTasks => taskPermissions.Export;

    private async Task RefreshTaskPermissionsAsync()
    {
        taskPermissions = taskPermissions with { Create = false, Edit = false, Delete = false, Export = false, Progress = false };
        try
        {
            taskPermissions = await TaskAuthorization.GetPermissionsAsync(projectId);
            if (!taskPermissions.View) DenyTaskAccess();
        }
        catch (Exception ex) { BlockTaskWritesOnReadFailure(ex); ExportLogger?.LogWarning(ex, "Task permissions could not refresh"); }
    }

    private async Task<bool> CheckTaskPermissionAsync(string permissionKey, int? actionProjectId = null)
    {
        try
        {
            await TaskAuthorization.EnsurePermissionAsync(actionProjectId ?? projectId, permissionKey);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            await RefreshTaskPermissionsAsync();
            NotifyTaskMessage(NotificationSeverity.Warning, "Access denied", "Your task permissions have changed. Refresh to check your current access.", 4500);
            return false;
        }
        catch (Exception ex)
        {
            BlockTaskWritesOnReadFailure(ex);
            ExportLogger?.LogWarning(ex, "Task action permissions could not be verified");
            NotifyTaskMessage(NotificationSeverity.Error, "Access check unavailable", UiFailure.Read(ex, "Task permissions"), 5000);
            return false;
        }
    }
}
