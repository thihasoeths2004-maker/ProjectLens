using ProjectLens.Services;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private string? taskReadError;
    private bool retryingTaskRead, reloadTaskMetadata;
    private void SetTaskReadFailure(Exception error, string subject, bool metadata = false)
    {
        taskReadError = UiFailure.Read(error, subject);
        reloadTaskMetadata |= metadata;
    }
    private void BlockTaskWritesOnReadFailure(Exception error)
    {
        // Retain the last loaded view/draft; no new reads or writes are authorized by this cache.
        taskPermissions = taskPermissions with { Create = false, Edit = false, Delete = false, Export = false, Progress = false };
        SetTaskReadFailure(error, "Task permissions", metadata: allWBSPhases.Count == 0);
    }
    private async Task RetryTaskReadAsync()
    {
        if (retryingTaskRead || isLoading || isPageLoading) return;
        retryingTaskRead = true;
        try
        {
            if (HasPendingEdit)
            {
                if (!await CheckTaskPermissionAsync(projectId, "tasks.view")) return;
                if (editingRow is not null && !await RefreshRowAccessAsync(editingRow)) return;
                taskReadError = null;
                return;
            }
            if (reloadTaskMetadata || projectId <= 0 || allProjects.Count == 0)
            {
                taskReadError = null;
                await LoadProjectData();
                if (!taskPermissions.View || taskReadError is not null) return;
                await LoadPhaseData();
                if (!taskPermissions.View || taskReadError is not null) return;
            }
            else if (!await CheckTaskPermissionAsync(projectId, "tasks.view")) return;
            taskReadError = null; reloadTaskMetadata = false;
            if (wbsGrid is not null) await wbsGrid.Reload();
        }
        catch (UnauthorizedAccessException) { DenyTaskAccess(); }
        catch (Exception ex)
        {
            ExportLogger?.LogWarning(ex, "Task read could not recover for {ProjectId}", projectId);
            SetTaskReadFailure(ex, "Tasks", metadata: true);
        }
        finally { retryingTaskRead = false; }
    }
}
