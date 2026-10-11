using ProjectLens.Application.Interfaces.Services;
using Microsoft.AspNetCore.Components;
using Radzen;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [Inject] protected ITaskAuthorization TaskAuthorization { get; set; } = default!;
    private TaskPermissionSet taskPermissions = TaskPermissionSet.None;
    private bool canCreateTasks => taskPermissions.Create;
    private bool canEditTasks => taskPermissions.Edit;
    private bool canDeleteTasks => taskPermissions.Delete;
    private bool canExportTasks => taskPermissions.Export;

    private async Task RefreshTaskPermissionsAsync()
    {
        taskPermissions = TaskPermissionSet.None;
        taskPermissions = await TaskAuthorization.GetPermissionsAsync(projectId);
    }

    private async Task<bool> CheckTaskPermissionAsync(string permissionKey, int? actionProjectId = null)
    {
        try
        {
            await TaskAuthorization.EnsurePermissionAsync(actionProjectId ?? projectId, permissionKey);
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            await RefreshTaskPermissionsAsync();
            NotifyTaskMessage(NotificationSeverity.Warning, "Access denied", ex.Message, 4500);
            return false;
        }
    }
}
