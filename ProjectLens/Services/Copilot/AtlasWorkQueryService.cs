using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed partial class AtlasWorkQueryService(IDbContextFactory<ApplicationDbContext> factory,
    IPermissionService permissions, ICurrentUserService currentUser, TimeProvider clock)
{
    private static readonly JsonSerializerOptions JsonOptions = new();
    private DateTime Today => ExternalReviewRules.Today(clock.GetUtcNow()).ToDateTime(TimeOnly.MinValue);
    private static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    private static string Json(object value) => JsonSerializer.Serialize(value, JsonOptions);
    private sealed record QueryScope(AtlasAccessScope Caller, AtlasTaskQuery Filter, Dictionary<int,string> Projects);

    private async Task<QueryScope> ResolveAsync(ApplicationDbContext db, AtlasWorkRequest request, bool progress)
    {
        if (request is null || request.Filter is null || request.ProjectIds is null) throw new ArgumentException("Provide query options.");
        if (request.ProjectIds.Length > 100 || request.ProjectIds.Any(id => id <= 0)) throw new ArgumentException("Choose up to 100 valid projects.");
        var caller = await AtlasAccessScope.LoadAsync(factory, currentUser);
        var filter = Clone(request.Filter);
        switch (request.Scope)
        {
            case "me":
                if (filter.AssigneeId.HasValue && filter.AssigneeId != caller.ActorId) throw new ArgumentException("Personal scope uses the signed-in person's assignments. Use an authorized team/project scope for a named teammate.");
                filter.AssigneeId = caller.ActorId; break;
            case "my_reviews":
                if (filter.ReviewerId.HasValue && filter.ReviewerId != caller.ActorId) throw new ArgumentException("Personal review scope uses the signed-in reviewer.");
                filter.ReviewerId = caller.ActorId; break;
            case "team":
                if (caller.TeamId is null) throw new ArgumentException("Choose projects when no team is selected.");
                break;
            case "accessible": break;
            case "projects":
                if (request.ProjectIds.Length == 0) throw new ArgumentException("Select the project or projects to query.");
                break;
            default: throw new ArgumentException("Scope must be me, my_reviews, team, accessible or projects.");
        }
        // Validate all typed conditions even for an empty result.
        AtlasTaskPage.CreateMatches([], filter);
        if (filter.TaskStatus > 4) throw new ArgumentException("Unknown task status.");
        if (!string.IsNullOrWhiteSpace(filter.ExceptionKind)) AtlasMetrics.MatchesException(new(), filter.ExceptionKind, Today);
        filter.DelayKind = AtlasPhaseDelay.Normalize(filter.DelayKind);
        var ids = await permissions.GetAccessibleProjectIdsAsync(caller.ActorId, "tasks.view", caller.Administrator && request.Scope != "team" ? null : caller.TeamId);
        if (progress || filter.TaskStatus.HasValue || filter.EffortOverrunOnly || filter.SortBy == "overrunHours" || !string.IsNullOrWhiteSpace(filter.ExceptionKind) || filter.DelayKind is not null)
        {
            var progressIds = await permissions.GetAccessibleProjectIdsAsync(caller.ActorId, "tasks.progress.view", caller.Administrator && request.Scope != "team" ? null : caller.TeamId);
            ids = ids.Intersect(progressIds).ToArray();
        }
        var projects = await db.Projects.AsNoTracking().Where(p => ids.Contains(p.Id) &&
            (caller.Administrator || p.TeamId == caller.TeamId) && (request.Scope != "team" || p.TeamId == caller.TeamId))
            .Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name);
        if (request.ProjectIds.Any(id => !projects.ContainsKey(id))) throw AtlasAccessScope.Denied();
        if (request.ProjectIds.Length > 0) projects = projects.Where(p => request.ProjectIds.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value);
        if (projects.Count == 0) throw AtlasAccessScope.Denied();
        filter.Skip = Math.Max(0, filter.Skip); filter.Take = Math.Clamp(filter.Take, 1, 100);
        return new(caller, filter, projects);
    }

    private static IQueryable<TaskDetail> PhaseFilters(IQueryable<TaskDetail> q, AtlasTaskQuery f)
    {
        if (f.EffortOverrunOnly && f.MatchLevel == "phase")
            q = q.Where(d => d.TaskStatus != 4 && d.ManHours >= 0 && d.ActualManHours >= 0 && d.ActualManHours > d.ManHours);
        if (f.AssigneeId.HasValue) q = q.Where(d => d.StaffId == f.AssigneeId);
        if (f.ReviewerId.HasValue) q = q.Where(d => d.InternalReviewerId == f.ReviewerId);
        if (f.Status.HasValue) q = q.Where(d => d.TaskStatus == f.Status);
        if (f.OpenOnly) q = q.Where(d => d.TaskStatus == 0 || d.TaskStatus == 1 || d.TaskStatus == 3);
        if (!string.IsNullOrWhiteSpace(f.PhaseName)) q = q.Where(d => d.ProjectPhase.PhaseMaster.Name.ToLower() == f.PhaseName.Trim().ToLower());
        if (!string.IsNullOrWhiteSpace(f.TaskName)) q = q.Where(d => d.Task.Name.ToLower().Contains(f.TaskName.Trim().ToLower()));
        var start = AtlasTaskQuery.Day(f.Start); var end = AtlasTaskQuery.Day(f.End);
        if (start.HasValue || end.HasValue) q = f.DateField switch {
            "plannedStart" => q.Where(d => (!start.HasValue || d.PlanStartDate!.Value.Date >= start) && (!end.HasValue || d.PlanStartDate!.Value.Date <= end)),
            "actualStart" => q.Where(d => (!start.HasValue || d.ActualStartDate!.Value.Date >= start) && (!end.HasValue || d.ActualStartDate!.Value.Date <= end)),
            "actualEnd" => q.Where(d => (!start.HasValue || d.ActualEndDate!.Value.Date >= start) && (!end.HasValue || d.ActualEndDate!.Value.Date <= end)),
            _ => q.Where(d => (!start.HasValue || d.PlanEndDate!.Value.Date >= start) && (!end.HasValue || d.PlanEndDate!.Value.Date <= end)) };
        return q;
    }

    private sealed class PhaseRow
    {
        public int ProjectId { get; set; } public string ProjectName { get; set; } = "";
        public int PhaseId { get; set; } public string PhaseName { get; set; } = "";
        public int Id { get; set; } public int TaskId { get; set; } public string TaskName { get; set; } = "";
        public int? StaffId { get; set; } public string? Assignee { get; set; } public int? ReviewerId { get; set; } public string? Reviewer { get; set; }
        public byte Status { get; set; } public DateTime? PlannedStart { get; set; } public DateTime? PlannedEnd { get; set; }
        public DateTime? ActualStart { get; set; } public DateTime? ActualEnd { get; set; } public decimal? Planned { get; set; } public decimal? Actual { get; set; }
        public WBSTaskDetailDTO ToDto() => new() { TaskDetialId=Id,TaskId=TaskId,TaskName=TaskName,ProjectPhaseId=PhaseId,AssigneeId=StaffId,AssigneeName=Assignee,
            InternalReviewerId=ReviewerId,InternalReviewerName=Reviewer,TaskStatus=Status,PlanStartDate=PlannedStart,PlanEndDate=PlannedEnd,
            ActualStartDate=ActualStart,ActualEndDate=ActualEnd,PlanManHour=Planned,ActualManHour=Actual };
        public TaskDetail ToEntity() => new() { Id=Id,TaskId=TaskId,Task=new(){Name=TaskName},ProjectPhaseId=PhaseId,StaffId=StaffId,InternalReviewerId=ReviewerId,TaskStatus=Status,
            PlanStartDate=PlannedStart,PlanEndDate=PlannedEnd,ActualStartDate=ActualStart,ActualEndDate=ActualEnd,ManHours=Planned,ActualManHours=Actual,
            ProjectPhase=new(){ProjectId=ProjectId,PhaseMaster=new(){Name=PhaseName}} };
    }

    private static IQueryable<PhaseRow> SelectPhaseRows(ApplicationDbContext db, IQueryable<TaskDetail> query) =>
        query.Select(d => new PhaseRow {
            ProjectId=d.ProjectPhase.ProjectId,ProjectName=d.ProjectPhase.Project.Name,PhaseId=d.ProjectPhaseId,PhaseName=d.ProjectPhase.PhaseMaster.Name,
            Id=d.Id,TaskId=d.TaskId,TaskName=d.Task.Name,StaffId=d.StaffId,Assignee=d.Staff==null?null:d.Staff.Name,ReviewerId=d.InternalReviewerId,
            Reviewer=db.Staffs.Where(s=>s.Id==d.InternalReviewerId).Select(s=>s.Name).FirstOrDefault(),Status=d.TaskStatus,PlannedStart=d.PlanStartDate,PlannedEnd=d.PlanEndDate,
            ActualStart=d.ActualStartDate,ActualEnd=d.ActualEndDate,Planned=d.ManHours,Actual=d.ActualManHours
        });

    private async Task<List<PhaseRow>> MatchingRowsAsync(ApplicationDbContext db, QueryScope scope,HashSet<(int,int)>? overdueTasks=null)
    {
        var ids = scope.Projects.Keys.ToArray();
        var baseQuery = db.TaskDetails.AsNoTracking().Where(d => ids.Contains(d.ProjectPhase.ProjectId));
        if (overdueTasks is null && string.IsNullOrWhiteSpace(scope.Filter.ExceptionKind)) baseQuery = PhaseFilters(baseQuery, scope.Filter);
        var rows = await SelectPhaseRows(db, baseQuery).Take(50_001).ToListAsync();
        if (rows.Count > 50_000) throw new ArgumentException("This analysis exceeds the read limit. Choose fewer projects or a narrower task filter.");
        var fieldIds = scope.Filter.CustomFieldId.HasValue ? new[]{scope.Filter.CustomFieldId.Value} : Array.Empty<int>();
        var fields = fieldIds.Length == 0 ? [] : await db.ProjectPhaseCustomFields.AsNoTracking().Where(f => ids.Contains(f.ProjectPhase.ProjectId) && fieldIds.Contains(f.Id))
            .Select(f => new WBSPhaseCustomColumnDto { Id=f.Id,ProjectPhaseId=f.ProjectPhaseId,FieldName=f.FieldName,DataType=f.DataType }).ToListAsync();
        if (fieldIds.Length > 0 && fields.Count == 0) throw new ArgumentException("The custom field is not available in the selected projects.");
        foreach (var field in fields)
            AtlasTaskQuery.CompareCustom(field.DataType, null, scope.Filter.CustomOperator, scope.Filter.CustomValue);
        var values = fieldIds.Length == 0 ? [] : await db.TaskCustomValues.AsNoTracking().Where(v => fieldIds.Contains(v.CustomFieldId))
            .Select(v => new { v.TaskId,v.CustomFieldId,v.Value }).ToListAsync();
        var valuesByField=values.ToLookup(v=>(v.TaskId,v.CustomFieldId));
        var result = new List<PhaseRow>();
        var today = Today;
        foreach (var project in rows.GroupBy(r => r.ProjectId))
        {
            // A custom-field reference belongs to one configured project phase.
            // Other projects cannot match it, even when the actor may read them.
            if (fieldIds.Length > 0 && !project.Any(r => fields.Any(f => f.ProjectPhaseId == r.PhaseId))) continue;
            if (overdueTasks is not null)
                foreach (var task in project.GroupBy(row => row.TaskId))
                {
                    var assessment = AssessTask(task, today);
                    if (assessment.Status is 0 or 1 or 3 && assessment.IsDeadlineOverdue == true)
                        overdueTasks.Add((project.Key, task.Key));
                }
            var grid = new WBSGridDataDTO {
                Phases=project.GroupBy(r=>r.PhaseId).Select(g=>new WBSPhaseDTO{ProjectPhaseId=g.Key,Name=g.First().PhaseName,CustomColumns=fields.Where(f=>f.ProjectPhaseId==g.Key).ToList()}).ToList(),
                Rows=project.GroupBy(r=>r.TaskId).Select(g=>new WBSGridRowDTO{TaskId=g.Key,TaskName=g.First().TaskName,Phases=g.Select(r=>{
                    var dto=r.ToDto();dto.CustomColumns=fields.Where(f=>f.ProjectPhaseId==r.PhaseId).Select(f=>new WBSPhaseCustomColumnDto{Id=f.Id,ProjectPhaseId=f.ProjectPhaseId,FieldName=f.FieldName,DataType=f.DataType,Value=valuesByField[(r.TaskId,f.Id)].FirstOrDefault()?.Value??""}).ToList();return dto;
                }).ToList()}).ToList() };
            var matches = AtlasTaskLink.Match(grid,scope.Filter,today);
            var byTask=project.ToLookup(r=>r.TaskId);
            result.AddRange(matches.Rows.SelectMany(row=>byTask[row.TaskId].Where(r=>matches.MatchingPhases[row.TaskId].Contains(r.PhaseId))));
        }
        return result;
    }

    public async Task<string> SearchAsync(AtlasWorkRequest request)
    {
        await using var db=await factory.CreateDbContextAsync();
        var scope=await ResolveAsync(db,request,false);
        var rows=await MatchingRowsAsync(db,scope);
        var groups=rows.GroupBy(r=>(r.ProjectId,r.TaskId)).ToList();
        // Match already preserves per-project sorting. Merge across projects explicitly.
        object? Sort(IGrouping<(int ProjectId,int TaskId),PhaseRow> g)=>scope.Filter.SortBy switch {
            "name"=>g.First().TaskName,"plannedEnd"=>g.Max(r=>r.PlannedEnd),"actualEnd"=>g.Max(r=>r.ActualEnd),
            "plannedHours"=>g.Any(r=>r.Planned.HasValue)?g.Sum(r=>r.Planned):null,"actualHours"=>g.Any(r=>r.Actual.HasValue)?g.Sum(r=>r.Actual):null,
            "overrunHours"=>AtlasTaskQuery.RecordedOverrun(g.Select(r=>r.ToEntity())),_=>g.Key.TaskId };
        groups=(scope.Filter.Descending?groups.OrderByDescending(Sort):groups.OrderBy(Sort)).ThenBy(g=>g.Key.ProjectId).ThenBy(g=>g.Key.TaskId).ToList();
        var skip=groups.Count>0&&scope.Filter.Skip>=groups.Count?0:scope.Filter.Skip;
        var selected=groups.Skip(skip).Take(scope.Filter.Take).ToList();
        var matchingDetailIds = selected.SelectMany(g => g.Select(r => r.Id)).ToHashSet();
        var displayRows = selected.SelectMany(g => g).ToList();
        var projects=selected.Select(g=>g.Key.ProjectId).Distinct().ToArray();
        var taskIds=selected.Select(g=>g.Key.TaskId).Distinct().ToArray();
        if (scope.Filter.IncludeAllPhases && selected.Count > 0)
        {
            var selectedKeys = selected.Select(g => g.Key).ToHashSet();
            var expanded = await SelectPhaseRows(db, db.TaskDetails.AsNoTracking().Where(d =>
                projects.Contains(d.ProjectPhase.ProjectId) && taskIds.Contains(d.TaskId))).Take(50_001).ToListAsync();
            if (expanded.Count > 50_000) throw new ArgumentException("Too many context phases. Narrow the projects or page size.");
            displayRows = expanded.Where(r => selectedKeys.Contains((r.ProjectId, r.TaskId))).ToList();
        }
        var displayLookup = displayRows.ToLookup(r => (r.ProjectId, r.TaskId));
        var detailIds=displayRows.Select(r=>r.Id).ToArray();
        var remarks=await db.TaskDetails.AsNoTracking().Where(d=>detailIds.Contains(d.Id)).Select(d=>new{d.Id,d.Remark}).ToDictionaryAsync(d=>d.Id,d=>d.Remark);
        var phaseIds=displayRows.Select(r=>r.PhaseId).Distinct().ToArray();
        var customDefinitions=await db.ProjectPhaseCustomFields.AsNoTracking().Where(f=>phaseIds.Contains(f.ProjectPhaseId))
            .Select(f=>new{f.ProjectPhaseId,CustomFieldId=f.Id,f.FieldName,f.DataType,f.Unit,f.ShowInGrid,f.DisplayOrder}).ToListAsync();
        var customs=await db.TaskCustomValues.AsNoTracking().Where(v=>taskIds.Contains(v.TaskId)&&phaseIds.Contains(v.CustomField.ProjectPhaseId)&&projects.Contains(v.CustomField.ProjectPhase.ProjectId))
            .Select(v=>new{v.TaskId,PhaseId=v.CustomField.ProjectPhaseId,CustomFieldId=v.CustomFieldId,v.CustomField.FieldName,v.CustomField.DataType,v.CustomField.Unit,v.CustomField.ShowInGrid,v.CustomField.DisplayOrder,v.Value}).ToListAsync();
        var customLookup=customs.ToLookup(v=>(v.TaskId,v.CustomFieldId));
        var definitionLookup=customDefinitions.ToLookup(f=>f.ProjectPhaseId);
        return Json(new {
            ResultKind="tasks",Scope=request.Scope,Filter=scope.Filter,ProjectId=scope.Projects.Count==1?(int?)scope.Projects.Keys.Single():null,
            ProjectName=scope.Projects.Count==1?scope.Projects.Values.Single():null,AsOfDate=DateOnly.FromDateTime(Today),
            TotalCount=groups.Count,Offset=skip,ReturnedCount=selected.Count,NextOffset=skip+selected.Count<groups.Count?(int?)(skip+selected.Count):null,
            Projects=projects.Select(id=>new{ProjectId=id,ProjectName=scope.Projects[id],SourceUrl=AtlasTaskLink.Create(id,scope.Filter)}),
            Tasks=selected.Select(g=>new{ProjectId=g.Key.ProjectId,ProjectName=g.First().ProjectName,TaskId=g.Key.TaskId,TaskName=g.First().TaskName,
                Phases=displayLookup[g.Key].OrderBy(r => r.PhaseId).Select(r=> { var delay=AtlasPhaseDelay.Assess(r.ToEntity(),Today); return new {TaskDetailId=r.Id,ProjectPhaseId=r.PhaseId,PhaseName=r.PhaseName,StatusCode=r.Status,AssigneeId=r.StaffId,AssigneeName=r.Assignee,
                    ReviewerId=r.ReviewerId,ReviewerName=r.Reviewer,PlannedStartDate=r.PlannedStart?.ToString("yyyy-MM-dd"),PlannedEndDate=r.PlannedEnd?.ToString("yyyy-MM-dd"),
                    ActualStartDate=r.ActualStart?.ToString("yyyy-MM-dd"),ActualEndDate=r.ActualEnd?.ToString("yyyy-MM-dd"),PlannedHours=r.Planned,ActualHours=r.Actual,
                    ScheduleVarianceDays=delay.ScheduleVarianceDays,ScheduleVarianceUsesToday=delay.ScheduleVarianceUsesToday,
                    EffortVarianceHours=delay.EffortVarianceHours,DelayReason=delay.Reason,MatchesQuery=matchingDetailIds.Contains(r.Id),
                    IsDelayMatch=matchingDetailIds.Contains(r.Id) && (scope.Filter.DelayKind is not null || scope.Filter.EffortOverrunOnly || scope.Filter.ExceptionKind?.ToLowerInvariant() is "overrun" or "overdue" or "deliveredlate"),Remark=remarks.GetValueOrDefault(r.Id),
                    CustomFields=definitionLookup[r.PhaseId].OrderBy(f=>f.DisplayOrder).ThenBy(f=>f.CustomFieldId).Select(f=>new{f.CustomFieldId,f.FieldName,f.DataType,f.Unit,f.ShowInGrid,Value=customLookup[(r.TaskId,f.CustomFieldId)].FirstOrDefault()?.Value})}; })}),
            Definition="Exact distinct project/task count over matching phases before paging. Only matching phases are shown unless IncludeAllPhases=true was explicitly requested. MatchesQuery=false marks an extra context phase; it does not affect counts, filtering or ranking. EffortVarianceHours is actual minus planned hours, separate from calendar-day schedule variance. Missing values are unknown. Use the supplied filtered links."
        });
    }
}
