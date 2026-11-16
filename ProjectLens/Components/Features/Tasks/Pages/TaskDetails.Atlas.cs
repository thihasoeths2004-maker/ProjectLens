using Microsoft.AspNetCore.Components;
using ProjectLens.Infrastructure.Services.Copilot;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Tasks.Pages;

public partial class TaskDetails
{
    [SupplyParameterFromQuery(Name = "atlas")] public string? AtlasFilter { get; set; }
    private bool HasAtlasFilter => !string.IsNullOrWhiteSpace(AtlasFilter) && DashboardProject == projectId;
    private string? atlasFilterError;
    private IReadOnlyList<string> atlasFilterLabels = [];
    private bool atlasPhaseSelectionInitialized;
    private async Task<List<WBSGridRowDTO>> ApplyAtlasFilterAsync(WBSGridDataDTO data)
    {
        if (!HasAtlasFilter)
        {
            atlasPhaseSelectionInitialized = false;
            atlasFilterLabels = [];
            return data.Rows;
        }
        atlasFilterError = null;
        atlasFilterLabels = [];
        try
        {
            var filter = AtlasTaskLink.Parse(AtlasFilter!);
            if ((!string.IsNullOrWhiteSpace(filter.ExceptionKind) || filter.TaskStatus.HasValue || filter.EffortOverrunOnly || filter.SortBy == "overrunHours") && !await CheckTaskPermissionAsync(projectId, "tasks.progress.view"))
                throw new UnauthorizedAccessException("Project-progress access is required for this Atlas filter.");
            var matches = AtlasTaskLink.Match(data, filter, ProjectLens.Shared.Constants.ExternalReviewRules.Today(DateTimeOffset.UtcNow).ToDateTime(TimeOnly.MinValue));
            if (!atlasPhaseSelectionInitialized)
            {
                var phaseIds = matches.PhaseIds;
                var firstMatch = data.Phases.FirstOrDefault(p => p.ProjectPhaseId is int id && phaseIds.Contains(id));
                if (firstMatch is not null) PhaseSetting(new[] { firstMatch.PhaseId });
                atlasPhaseSelectionInitialized = true;
            }
            atlasFilterLabels = DescribeAtlasFilters(filter, data);
            var visiblePhases = data.Phases.Where(p => selectedPhases.Contains(p.PhaseId) && p.ProjectPhaseId.HasValue)
                .Select(p => p.ProjectPhaseId!.Value).ToHashSet();
            return matches.InPhases(visiblePhases);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException)
        {
            atlasFilterError = ex.Message;
            return [];
        }
    }

    private static IReadOnlyList<string> DescribeAtlasFilters(AtlasTaskQuery filter, WBSGridDataDTO data)
    {
        var labels = new List<string>();
        var phases = data.Rows.SelectMany(row => row.Phases).ToList();
        if (filter.AssigneeId is int assigneeId)
            labels.Add("Assigned to: " + (phases.FirstOrDefault(p => p.AssigneeId == assigneeId && !string.IsNullOrWhiteSpace(p.AssigneeName))?.AssigneeName ?? "Selected assignee"));
        if (filter.ReviewerId is int reviewerId)
            labels.Add("Reviewer: " + (phases.FirstOrDefault(p => p.InternalReviewerId == reviewerId && !string.IsNullOrWhiteSpace(p.InternalReviewerName))?.InternalReviewerName ?? "Selected reviewer"));
        if (filter.Status is byte status)
            labels.Add("Status: " + (status switch { 0 => "Not started", 1 => "In progress", 2 => "Completed", 3 => "On hold", 4 => "Cancelled", _ => "Unknown" }));
        if (filter.OpenOnly) labels.Add("Unfinished only");
        if (filter.TaskStatus is byte taskStatus) labels.Add("Task status: " + (taskStatus switch {0=>"Not started",1=>"In progress",2=>"Completed",3=>"On hold",4=>"Cancelled",_=>"Unknown"}));
        if (filter.EffortOverrunOnly) labels.Add("Recorded effort overrun");
        if (!string.IsNullOrWhiteSpace(filter.PhaseName)) labels.Add("Phase: " + filter.PhaseName.Trim());
        if (!string.IsNullOrWhiteSpace(filter.TaskName)) labels.Add("Task contains: " + filter.TaskName.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Start) || !string.IsNullOrWhiteSpace(filter.End))
        {
            var date = filter.DateField switch { "plannedStart" => "Planned start", "actualStart" => "Actual start", "actualEnd" => "Actual end", _ => "Planned end" };
            labels.Add($"{date}: {filter.Start ?? "any date"} to {filter.End ?? "any date"} (inclusive)");
        }
        if (filter.CustomFieldId is int fieldId)
        {
            var field = data.Phases.SelectMany(p => p.CustomColumns).FirstOrDefault(f => f.Id == fieldId);
            var operation = filter.CustomOperator switch { "eq" => "=", "gt" => ">", "gte" => "≥", "lt" => "<", "lte" => "≤", "contains" => "contains", "empty" => "is empty", _ => filter.CustomOperator };
            labels.Add($"{field?.FieldName ?? "Custom field"} {operation}{(filter.CustomOperator == "empty" ? "" : " " + filter.CustomValue)}");
        }
        if (!string.IsNullOrWhiteSpace(filter.ExceptionKind))
            labels.Add(filter.ExceptionKind.ToLowerInvariant() switch { "overdue" => "Overdue work", "deliveredlate" => "Delivered late", "upcoming" => "Due within 7 days", "overrun" => "Effort overrun", "unassessed" => "Deadline unassessed", _ => "Task exception" });
        if (filter.SortBy != "taskId" || filter.Descending)
        {
            var sort = filter.SortBy switch { "name" => "Task name", "plannedEnd" => "Planned end", "actualEnd" => "Actual end", "plannedHours" => "Planned hours", "actualHours" => "Actual hours", "overrunHours" => "Hours over plan", _ => "Task order" };
            labels.Add($"Sort: {sort}, {(filter.Descending ? "descending" : "ascending")}");
        }
        return labels;
    }
    private void ClearAtlasFilter()
    {
        if (BlockPendingEdit()) return;
        NavigationManager?.NavigateTo($"/task-details?project={projectId}&view={lifecycleView}", forceLoad: true);
    }
}
