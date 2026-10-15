using System.Globalization;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Tasks.Components;

public sealed record WBSTaskProfilePhase(WBSProgressTaskPhaseDTO Assessment, WBSTaskDetailDTO Detail);

// One isolated saved row, built only when its profile is opened. The project
// progress cache remains small and never receives reviewers, remarks or fields.
public sealed class WBSTaskProfileSnapshot
{
    public required int ProjectId { get; init; }
    public required string ProjectName { get; init; }
    public required WBSProgressTaskDTO Task { get; init; }
    public required IReadOnlyList<WBSTaskProfilePhase> Phases { get; init; }
    public required IReadOnlyList<string> UnassignedPhases { get; init; }
    public int Completed => Phases.Count(p => p.Assessment.Status == WBSDefaults.TASK_STATUS_COMPLETED);
    public decimal CompletionPercent => Phases.Count == 0 ? 0 : decimal.Round(100m * Completed / Phases.Count, 1);

    public static WBSTaskProfileSnapshot? Create(int projectId, string projectName, WBSGridRowDTO savedRow,
        IReadOnlyList<WBSPhaseDTO> projectPhases, DateTime assessmentDate)
    {
        if (projectId <= 0 || savedRow.TaskId <= 0) return null;
        var phaseIds = projectPhases.Where(p => p.ProjectPhaseId.HasValue).Select(p => p.ProjectPhaseId!.Value).ToHashSet();
        var details = savedRow.Phases.Where(p => p.HasTaskDetail && p.ProjectPhaseId.HasValue && phaseIds.Contains(p.ProjectPhaseId.Value))
            .Select(p =>
            {
                var detail = p.Clone();
                detail.AssigneePhoto = detail.InternalReviewerPhoto = null;
                detail.CustomColumns = detail.CustomColumns?.Where(f => f.ProjectPhaseId == detail.ProjectPhaseId)
                    .OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id).ToList();
                return detail;
            }).ToList();
        var calculated = WBSProgressCalculator.Calculate(new() { Phases = projectPhases.ToList(), Rows = [new() { TaskId = savedRow.TaskId, Phases = details }] }, assessmentDate);
        var task = calculated.Tasks.SingleOrDefault();
        if (task == null) return null;
        var assigned = details.ToDictionary(p => p.ProjectPhaseId!.Value);
        var assessments = task.Phases.ToDictionary(p => p.ProjectPhaseId);
        return new()
        {
            ProjectId = projectId, ProjectName = projectName, Task = task,
            Phases = projectPhases.Where(p => p.ProjectPhaseId.HasValue && assigned.ContainsKey(p.ProjectPhaseId.Value))
                .Select(p => new WBSTaskProfilePhase(assessments[p.ProjectPhaseId!.Value], assigned[p.ProjectPhaseId.Value])).ToList().AsReadOnly(),
            UnassignedPhases = projectPhases.Where(p => p.ProjectPhaseId.HasValue && !assigned.ContainsKey(p.ProjectPhaseId.Value))
                .Select(p => p.Name).ToList().AsReadOnly()
        };
    }
}

public static class WBSTaskProfileFormat
{
    public static string Date(DateTime? value) => value.HasValue && value.Value.Date != DateTime.MinValue.Date
        ? value.Value.ToString("dd MMM yyyy", CultureInfo.CurrentCulture) : "Not recorded";
    public static string Number(decimal value) => value.ToString($"N{(decimal.GetBits(value)[3] >> 16) & 0xff}", CultureInfo.InvariantCulture);
    public static string Hours(decimal? value) => value.HasValue ? Number(value.Value) + " h" : "Not recorded";
    public static string Person(string? value) => string.IsNullOrWhiteSpace(value) ? "Not assigned" : value;
    public static string Remark(string? value)
    {
        // Hide only the known generated bulk-test notes in the profile.
        // Keep saved data and ordinary user remarks intact.
        var remark = value?.Trim();
        return string.IsNullOrEmpty(remark) || remark is
            "Paging/search/sort/filter/export fixture. Completed bulk tasks have final deadline + hour overruns; in-progress bulk tasks have first-phase hour overruns." or
            "Paging/search/sort/filter/export fixture. Completed bulk tasks have final deadline + hour overruns; in-progress bulk tasks have first-phase hour overruns and final target yesterday."
            ? "Not recorded" : value!;
    }
    public static string Custom(WBSPhaseCustomColumnDto field)
    {
        if (string.IsNullOrWhiteSpace(field.Value)) return "Not recorded";
        string result = field.Value;
        if (CustomFieldTypes.TryParse(field.DataType, field.Value, out var parsed))
            result = parsed switch
            {
                decimal number => Number(number),
                bool boolean => boolean ? "Yes" : "No",
                DateTime date when CustomFieldTypes.HasLegacyTime(field.DataType) => date.ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture),
                DateTime date => Date(date),
                _ => field.Value
            };
        return string.IsNullOrWhiteSpace(field.Unit) ? result : $"{result} {field.Unit}";
    }
}
