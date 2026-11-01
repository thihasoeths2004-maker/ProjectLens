using Microsoft.AspNetCore.Components;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [SupplyParameterFromQuery(Name = "project")] public int? DashboardProject { get; set; }
    [SupplyParameterFromQuery(Name = "task")] public int? DashboardTask { get; set; }
    private bool dashboardLocateAttempted;
    private bool dashboardProjectApplied;

    private async Task LocateDashboardTaskAsync()
    {
        if (dashboardLocateAttempted || DashboardTask is not > 0 || DashboardProject != projectId ||
            !LocateDataReady(projectId) || wbsGrid == null || isLoading || isPageLoading) return;
        dashboardLocateAttempted = true;
        var task = progressSummary!.Tasks.FirstOrDefault(t => t.TaskId == DashboardTask.Value);
        if (task == null)
        {
            NotifyTaskMessage(Radzen.NotificationSeverity.Info, "Task unavailable", "This task is no longer in the selected project. Refresh the WBS to see current tasks.", 4000);
            return;
        }
        var result = await LocateProgressTaskAsync(new WBSGridLocateRequest(projectId, DashboardTask.Value, null,
            WBSProgressTaskQuery.StatusCategory(task.Status)), CancellationToken.None);
        if (result.Located) await ProgressTaskLocatedAsync();
        else if (!string.IsNullOrWhiteSpace(result.Message)) NotifyTaskMessage(Radzen.NotificationSeverity.Info, "Task location", result.Message, 4000);
    }
}
