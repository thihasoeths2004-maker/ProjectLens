using System.Globalization;
using Microsoft.JSInterop;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    private WBSGridDataDTO? progressData;
    private WBSProgressSummaryDTO? progressSummary;
    private int progressProjectId;
    private bool progressNeedsRefresh;
    private async Task<bool> CanViewProgressAsync()
    {
        if (taskProfileOpen) return false;
        if (projectId <= 0) return false;
        try
        {
            var allowed = await CheckTaskPermissionAsync(projectId, "tasks.progress.view");
            // This callback runs in the separately mounted progress component.
            // Render the page too, so revoked access removes its summary.
            if (!locatePageDisposed) await InvokeAsync(StateHasChanged);
            return allowed;
        }
        catch (Exception)
        {
            NotifyTaskMessage(Radzen.NotificationSeverity.Error, "Progress unavailable",
                "Project access could not be verified. Please refresh and try again.", 4000);
            return false;
        }
    }

    private async Task<DateTime> ResolveProgressDateAsync()
    {
        try
        {
            if (JSRuntime != null)
            {
                var localDate = await JSRuntime.InvokeAsync<string>("projectLensUi.getLocalDate");
                if (DateTime.TryParseExact(localDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var today))
                    return today.Date;
            }
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            // Keep saved status counts available during an interop disconnect.
        }
        return DateTime.Today;
    }

    private async Task<WBSProgressSummaryDTO?> RefreshProgressDateAsync()
    {
        var refreshingProjectId = projectId;
        var today = await ResolveProgressDateAsync();
        if (locatePageDisposed || projectId != refreshingProjectId || progressProjectId != projectId || progressNeedsRefresh)
            return null;
        if (progressData != null && progressSummary?.AsOfDate != today)
            progressSummary = WBSProgressCalculator.Calculate(progressData, today);
        return progressSummary;
    }

    private void CaptureProgress(WBSGridDataDTO data, int loadedProjectId, DateTime today)
    {
        if (loadedProjectId <= 0) { ClearProgress(); return; }
        progressData = new()
        {
            Phases = data.Phases.Select(phase => new WBSPhaseDTO
            {
                PhaseId = phase.PhaseId, ProjectPhaseId = phase.ProjectPhaseId, Name = phase.Name
            }).ToList(),
            Rows = data.Rows.Select(ProgressRow).ToList()
        };
        progressProjectId = loadedProjectId;
        progressSummary = WBSProgressCalculator.Calculate(progressData, today);
        progressNeedsRefresh = false;
    }

    private static WBSGridRowDTO ProgressRow(WBSGridRowDTO row) => new()
    {
        TaskId = row.TaskId,
        Phases = row.Phases.Select(phase => new WBSTaskDetailDTO
        {
            TaskDetialId = phase.TaskDetialId, ProjectPhaseId = phase.ProjectPhaseId,
            TaskName = phase.TaskName, AssigneeName = phase.AssigneeName,
            TaskStatus = phase.TaskStatus, PlanStartDate = phase.PlanStartDate, PlanEndDate = phase.PlanEndDate,
            ActualStartDate = phase.ActualStartDate, ActualEndDate = phase.ActualEndDate,
            PlanManHour = phase.PlanManHour, ActualManHour = phase.ActualManHour, CustomColumns = null
        }).ToList()
    };

    private void UpdateSavedProgress(WBSGridRowDTO row)
    {
        if (progressData == null || progressProjectId != projectId) return;
        var index = progressData.Rows.FindIndex(saved => saved.TaskId == row.TaskId);
        if (index >= 0) progressData.Rows[index] = ProgressRow(row);
        else progressData.Rows.Add(ProgressRow(row));
        progressSummary = WBSProgressCalculator.Calculate(progressData, progressSummary!.AsOfDate);
    }

    private void RemoveSavedProgress(int removedProjectId, int taskId)
    {
        if (progressData == null || progressProjectId != removedProjectId) return;
        progressData.Rows.RemoveAll(row => row.TaskId == taskId);
        progressSummary = WBSProgressCalculator.Calculate(progressData, progressSummary!.AsOfDate);
    }

    private void ClearProgress()
    {
        progressData = null;
        progressSummary = null;
        progressProjectId = 0;
        progressNeedsRefresh = false;
    }
}
