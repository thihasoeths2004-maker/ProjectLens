using Microsoft.AspNetCore.Components;
using ProjectLens.Components.Features.Tasks.Components;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [SupplyParameterFromQuery(Name = "project")] public int? DashboardProject { get; set; }
    [SupplyParameterFromQuery(Name = "task")] public int? DashboardTask { get; set; }
    [SupplyParameterFromQuery(Name = "focus")] public string? DashboardFocus { get; set; }
    [SupplyParameterFromQuery(Name = "phase")] public int? DashboardPhase { get; set; }
    private int? dashboardLocatedPhaseId;
    private string? DashboardStatusContext
    {
        get
        {
            if (!taskPermissions.Progress || DashboardProject != projectId || DashboardTask is not > 0) return null;
            var task = progressSummary?.Tasks.FirstOrDefault(t => t.TaskId == DashboardTask);
            if (task is null) return null;
            var visible = task.Phases.Where(p => allWBSPhases.Any(meta => meta.ProjectPhaseId == p.ProjectPhaseId && selectedPhases.Contains(meta.PhaseId))).ToList();
            var phase = visible.Count == 1 ? visible[0] : visible.FirstOrDefault(p => p.ProjectPhaseId == dashboardLocatedPhaseId);
            return $"{task.TaskName} · Overall task: {WBSProgressTaskQuery.Label(WBSProgressTaskQuery.StatusCategory(task.Status))}. " +
                (phase is null ? "WBS status columns show individual phases." : $"{phase.Name}: {WBSProgressTaskQuery.Label(WBSProgressTaskQuery.StatusCategory(phase.Status))}. WBS status columns show individual phases.");
        }
    }
    private bool dashboardLocateAttempted;
    private bool dashboardProjectApplied;

    private async Task LocateDashboardTaskAsync()
    {
        var directPhaseLink = DashboardPhase is > 0 && string.IsNullOrWhiteSpace(DashboardFocus);
        if (dashboardLocateAttempted || DashboardTask is not > 0 || DashboardProject != projectId ||
            !LocateDataReady(projectId, requireProgress: !directPhaseLink) || wbsGrid == null || isLoading || isPageLoading) return;
        dashboardLocateAttempted = true;

        if (directPhaseLink)
        {
            var phaseResult = await LocateGridTaskAsync(
                new WBSGridLocateRequest(projectId, DashboardTask.Value, DashboardPhase, default),
                CancellationToken.None, requireProgress: false);
            if (phaseResult.Located)
            {
                dashboardLocatedPhaseId = pendingGridLocate?.ProjectPhaseId;
                await ProgressTaskLocatedAsync();
            }
            else if (!string.IsNullOrWhiteSpace(phaseResult.Message))
                NotifyTaskMessage(Radzen.NotificationSeverity.Info, "Task location", phaseResult.Message, 4000);
            return;
        }

        var task = progressSummary!.Tasks.FirstOrDefault(t => t.TaskId == DashboardTask.Value);
        if (task == null)
        {
            NotifyTaskMessage(Radzen.NotificationSeverity.Info, "Task unavailable", "This task is no longer in the selected project. Refresh the WBS to see current tasks.", 4000);
            return;
        }
        var category = Enum.TryParse<DashboardTaskFilter>(DashboardFocus, true, out var focus) && Enum.IsDefined(focus)
            ? focus switch { DashboardTaskFilter.Overdue => WBSProgressCategory.DeadlineOverdue,
                DashboardTaskFilter.EffortOverrun => WBSProgressCategory.ManHourOverrun,
                _ => WBSProgressTaskQuery.StatusCategory(task.Status) }
            : WBSProgressTaskQuery.StatusCategory(task.Status);
        var result = await LocateProgressTaskAsync(new WBSGridLocateRequest(projectId, DashboardTask.Value, DashboardPhase,
            category), CancellationToken.None);
        if (result.Located) { dashboardLocatedPhaseId = pendingGridLocate?.ProjectPhaseId; await ProgressTaskLocatedAsync(); }
        else if (!string.IsNullOrWhiteSpace(result.Message)) NotifyTaskMessage(Radzen.NotificationSeverity.Info, "Task location", result.Message, 4000);
    }
}
