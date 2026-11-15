using Microsoft.AspNetCore.Components;
using ProjectLens.Domain.Enums;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [SupplyParameterFromQuery(Name = "view")] public string? ProjectView { get; set; }
    private TaskProjectLifecycleView lifecycleView = TaskProjectLifecycleView.Active;
    private bool invalidLifecycleView;
    private ProjectResponseDto? mismatchedProject;
    private bool routeObserved;
    private string? observedRoute;
    private static readonly LifecycleChoice[] LifecycleChoices =
    [
        new("Active", "Active"), new("Inactive", "Inactive"), new("OnHold", "On hold"),
        new("Completed", "Completed"), new("Cancelled", "Cancelled"), new("Archived", "Archived")
    ];
    private sealed record LifecycleChoice(string Value, string Text);
    private bool ShowProjectSelectionPrompt => projectId <= 0;
    private string? WorkspaceMode => taskPermissions.ReadOnlyReason is string reason
        ? CanShowBulkDelete ? $"{reason} Bulk deletion is available for this project." : reason
        : taskPermissions.PlanningOnly ? "Inactive — planning only. Status, actual dates and actual hours are read-only." : null;
    private static TaskProjectLifecycleView ViewFor(ProjectResponseDto p) => p.IsArchived ? TaskProjectLifecycleView.Archived :
        TaskProjectLifecycleRules.Normalize(p.Status, p.IsActive) switch
        {
            ProjectStatus.Active => TaskProjectLifecycleView.Active, ProjectStatus.OnHold => TaskProjectLifecycleView.OnHold,
            ProjectStatus.Completed => TaskProjectLifecycleView.Completed, ProjectStatus.Cancelled => TaskProjectLifecycleView.Cancelled,
            ProjectStatus.Inactive => TaskProjectLifecycleView.Inactive, _ => throw new UnauthorizedAccessException("Unsupported project lifecycle.")
        };

    private void ChangeLifecycle(string value)
    {
        if (BlockPendingEdit() || isLoading || isPageLoading || isExportInProgress) return;
        var view = TaskProjectLifecycleRules.Parse(value);
        NavigationManager?.NavigateTo($"/task-details?view={view}", forceLoad: true);
    }
    private string DraftTaskName
    {
        get => editDraft?.TaskName ?? editDraft?.Phases.FirstOrDefault()?.TaskName ?? "";
        set { if (editDraft != null) { taskNameInvalid = false; focusTaskName = false; editDraft.TaskName = value; foreach (var phase in editDraft.Phases) phase.TaskName = value; } }
    }
    private string? DisplayedTaskName(WBSGridRowDTO row, int phaseIndex) =>
        ReferenceEquals(row, editingRow) && editDraft != null ? DraftTaskName : row.Phases[phaseIndex].TaskName;

    private async Task<bool> ValidateLifecycleSelectionAsync(int targetProjectId)
    {
        var current = await IWBSService.GetAccessibleProjectAsync(targetProjectId)
            ?? throw new UnauthorizedAccessException();
        if (targetProjectId != projectId) return false;
        if (ViewFor(current) == lifecycleView) return true;
        var available = await IWBSService.GetAccessibleProjectsAsync(lifecycleView);
        if (targetProjectId != projectId) return false;
        mismatchedProject = current;
        allProjects = available;
        projectId = selectedProject = 0;
        allWBSTasks = [];
        allWBSPhases.Clear();
        cachedPhaseColumns.Clear();
        selectedPhases = [];
        count = countMain = 0;
        InvalidateFilteredExport();
        ClearProgress();
        return false;
    }
    private void OpenMatchingProject()
    {
        if (mismatchedProject == null || BlockPendingEdit()) return;
        var taskQuery = DashboardTask is > 0 ? $"&task={DashboardTask}" : "";
        if (DashboardPhase is > 0) taskQuery += $"&phase={DashboardPhase}";
        if (!string.IsNullOrWhiteSpace(DashboardFocus)) taskQuery += $"&focus={Uri.EscapeDataString(DashboardFocus)}";
        if (!string.IsNullOrWhiteSpace(AtlasFilter)) taskQuery += $"&atlas={Uri.EscapeDataString(AtlasFilter)}";
        NavigationManager?.NavigateTo($"/task-details?view={ViewFor(mismatchedProject)}&project={mismatchedProject.Id}{taskQuery}", forceLoad: true);
    }

    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        var route = $"{ProjectView}|{DashboardProject}|{DashboardTask}|{AtlasFilter}|{DashboardFocus}|{DashboardPhase}";
        var selectionMatches = AtlasFilter == null && DashboardProject == projectId && DashboardTask == null &&
            string.Equals(ProjectView, lifecycleView.ToString(), StringComparison.OrdinalIgnoreCase);
        if (routeObserved && observedRoute != route && !selectionMatches && !BlockPendingEdit())
            NavigationManager?.NavigateTo(NavigationManager.Uri, forceLoad: true);
        routeObserved = true;
        observedRoute = route;
    }
}
