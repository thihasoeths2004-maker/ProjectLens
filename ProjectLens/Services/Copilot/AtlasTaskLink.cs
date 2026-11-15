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
    {
        var phases = grid.Phases.Where(p => p.ProjectPhaseId.HasValue).ToDictionary(p => p.ProjectPhaseId!.Value);
        var details = grid.Rows.SelectMany(r => r.Phases.Where(p => p.HasTaskDetail && p.ProjectPhaseId.HasValue).Select(p => new TaskDetail
        {
            Id = p.TaskDetialId!.Value, TaskId = r.TaskId, Task = new() { Name = p.TaskName ?? "" },
            ProjectPhaseId = p.ProjectPhaseId!.Value, TaskStatus = p.TaskStatus ?? byte.MaxValue,
            StaffId = p.AssigneeId, InternalReviewerId = p.InternalReviewerId,
            PlanStartDate = p.PlanStartDate, PlanEndDate = p.PlanEndDate, ActualStartDate = p.ActualStartDate, ActualEndDate = p.ActualEndDate,
            ManHours = p.PlanManHour, ActualManHours = p.ActualManHour,
            ProjectPhase = new() { PhaseMaster = new() { Name = phases[p.ProjectPhaseId.Value].Name } }
        })).ToList();
        if (!string.IsNullOrWhiteSpace(query.ExceptionKind))
        {
            AtlasMetrics.MatchesException(new(), query.ExceptionKind, today);
            var ids = AtlasMetrics.Calculate(details, today).Tasks.Where(t => AtlasMetrics.MatchesException(t, query.ExceptionKind, today)).Select(t => t.TaskId).ToHashSet();
            details = details.Where(d => ids.Contains(d.TaskId)).ToList();
        }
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
        var page = AtlasTaskPage.CreateAll(details, query, custom);
        var byId = grid.Rows.ToDictionary(r => r.TaskId);
        return page.Details.Select(d => d.TaskId).Distinct().Select(id => byId[id]).ToList();
    }
}
