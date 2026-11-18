using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal static class AtlasTaskLink
{
    internal static string Create(int projectId, AtlasTaskQuery query) =>
        $"/task-details?project={projectId}&atlas={WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(query))}";

    internal static AtlasTaskQuery Parse(string encoded)
    {
        if (encoded.Length > 8000) throw new ArgumentException("This task filter link is too long.");
        try { return JsonSerializer.Deserialize<AtlasTaskQuery>(WebEncoders.Base64UrlDecode(encoded)) ?? throw new JsonException(); }
        catch (Exception ex) when (ex is FormatException or JsonException) { throw new ArgumentException("This task filter link is invalid."); }
    }

    internal static List<WBSGridRowDTO> Filter(WBSGridDataDTO grid, AtlasTaskQuery query, DateTime today)
        => Match(grid, query, today).Rows;

    internal static AtlasLinkedTaskRows Match(WBSGridDataDTO grid, AtlasTaskQuery query, DateTime today)
    {
        AtlasTaskQuery.ValidateMatchLevel(query);
        var phases = grid.Phases.Where(p => p.ProjectPhaseId.HasValue).ToDictionary(p => p.ProjectPhaseId!.Value);
        var details = grid.Rows.SelectMany(r => r.Phases.Where(p => p.HasTaskDetail && p.ProjectPhaseId.HasValue).Select(p => new TaskDetail
        {
            Id = p.TaskDetialId!.Value, TaskId = r.TaskId, Task = new() { Name = p.TaskName ?? r.TaskName ?? "" },
            ProjectPhaseId = p.ProjectPhaseId!.Value, TaskStatus = p.TaskStatus ?? byte.MaxValue,
            StaffId = p.AssigneeId, InternalReviewerId = p.InternalReviewerId,
            PlanStartDate = p.PlanStartDate, PlanEndDate = p.PlanEndDate, ActualStartDate = p.ActualStartDate, ActualEndDate = p.ActualEndDate,
            ManHours = p.PlanManHour, ActualManHours = p.ActualManHour,
            ProjectPhase = new() { PhaseMaster = new() { Name = phases[p.ProjectPhaseId.Value].Name } }
        })).ToList();
        if (!string.IsNullOrWhiteSpace(query.ExceptionKind))
        {
            AtlasMetrics.MatchesException(new(), query.ExceptionKind, today);
            if (query.MatchLevel == "task")
            {
                var ids = AtlasMetrics.Calculate(details, today).Tasks.Where(t => AtlasMetrics.MatchesException(t, query.ExceptionKind, today)).Select(t => t.TaskId).ToHashSet();
                details = details.Where(d => ids.Contains(d.TaskId)).ToList();
            }
            else details = details.Where(d => AtlasPhaseDelay.MatchesException(d, query.ExceptionKind, today)).ToList();
        }
        AtlasPhaseDelay.Normalize(query.DelayKind);
        if (!string.IsNullOrWhiteSpace(query.DelayKind))
            details = details.Where(d => AtlasPhaseDelay.Matches(d, query.DelayKind, today)).ToList();
        Func<TaskDetail, bool>? custom = null;
        if (query.CustomFieldId is int fieldId)
        {
            var field = grid.Phases.SelectMany(p => p.CustomColumns).SingleOrDefault(f => f.Id == fieldId)
                ?? throw new ArgumentException("The requested custom field is no longer in this project.");
            AtlasTaskQuery.CompareCustom(field.DataType, null, query.CustomOperator, query.CustomValue);
            var values = grid.Rows.SelectMany(r => r.Phases.SelectMany(p => (p.CustomColumns ?? []).Where(f => f.Id == fieldId)
                .Select(f => new { r.TaskId, PhaseId = p.ProjectPhaseId, f.Value }))).ToLookup(v => (v.TaskId, v.PhaseId));
            custom = d => d.ProjectPhaseId == field.ProjectPhaseId && AtlasTaskQuery.CompareCustom(field.DataType,
                values[(d.TaskId, d.ProjectPhaseId)].FirstOrDefault()?.Value, query.CustomOperator, query.CustomValue);
        }
        var page = AtlasTaskPage.CreateMatches(details, query, custom);
        if (query.TaskStatus is byte status)
        {
            if (status > 4) throw new ArgumentException("Unknown task status.");
            var taskIds=AtlasMetrics.Calculate(page.Details,today).Tasks.Where(t=>t.Status==status).Select(t=>t.TaskId).ToHashSet();
            page=page with{Details=page.Details.Where(d=>taskIds.Contains(d.TaskId)).ToList()};
        }
        var byId = grid.Rows.ToDictionary(r => r.TaskId);
        var matchingPhases = page.Details.GroupBy(d => d.TaskId).ToDictionary(g => g.Key, g => g.Select(d => d.ProjectPhaseId).ToHashSet());
        // WBS editing uses stable phase positions and the original full backing row.
        // MatchingPhases controls visibility; query results project those exact matches.
        return new(matchingPhases.Keys.Select(id => byId[id]).ToList(), matchingPhases, query.IncludeAllPhases);
    }
}

internal sealed record AtlasLinkedTaskRows(List<WBSGridRowDTO> Rows, Dictionary<int, HashSet<int>> MatchingPhases, bool IncludeAllPhases = false)
{
    internal HashSet<int> PhaseIds => IncludeAllPhases
        ? Rows.SelectMany(r => r.Phases).Where(p => p.ProjectPhaseId.HasValue).Select(p => p.ProjectPhaseId!.Value).ToHashSet()
        : MatchingPhases.Values.SelectMany(ids => ids).ToHashSet();
    internal List<WBSGridRowDTO> InPhases(HashSet<int> visiblePhases) =>
        Rows.Where(row => IncludeAllPhases ? row.Phases.Any(p => p.ProjectPhaseId is int id && visiblePhases.Contains(id))
            : MatchingPhases[row.TaskId].Overlaps(visiblePhases)).ToList();
}
