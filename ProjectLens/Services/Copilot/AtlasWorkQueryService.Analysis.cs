using Microsoft.EntityFrameworkCore;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed partial class AtlasWorkQueryService
{
    private static readonly string[] Metrics=["taskCount","openTaskCount","completedTaskCount","overdueCount","plannedHours","actualHours","overrunHours"];
    private static readonly string[] Groupings=["task","project","member","status","phase"];

    public async Task<string> AnalyzeAsync(AtlasWorkAnalysis request)
    {
        if (request is null || !Metrics.Contains(request.Metric) || !Groupings.Contains(request.GroupBy))
            throw new ArgumentException("Choose a supported metric and group: taskCount, openTaskCount, completedTaskCount, overdueCount, plannedHours, actualHours or overrunHours; grouped by task, project, member, status or phase.");
        await using var db=await factory.CreateDbContextAsync();
        var scope=await ResolveAsync(db,request,true);
        if(request.Metric=="overrunHours") { scope.Filter.EffortOverrunOnly=true; scope.Filter.MatchLevel="task"; }
        if(request.Metric=="openTaskCount")scope.Filter.OpenOnly=true;
        if(request.Metric=="completedTaskCount") { scope.Filter.TaskStatus=2; scope.Filter.MatchLevel="task"; }
        if(request.Metric=="overdueCount") { scope.Filter.ExceptionKind="overdue"; scope.Filter.MatchLevel="task"; }
        // Shared SQL plan for all task-hour rankings; this is an execution strategy,
        // not a tool or prompt dedicated to one wording of a user's question.
        if(request.GroupBy=="task" && request.Metric is "plannedHours" or "actualHours" or "overrunHours" &&
            scope.Filter.CustomFieldId is null && scope.Filter.TaskStatus is null && string.IsNullOrWhiteSpace(scope.Filter.ExceptionKind) && scope.Filter.DelayKind is null)
            return await AnalyzeTaskHoursSqlAsync(db,scope,request);
        var deadlines=new HashSet<(int ProjectId,int TaskId)>();
        var rows=await MatchingRowsAsync(db,scope,deadlines);
        var totals=Statistics(rows,deadlines);
        var buckets=new List<(string Name,List<PhaseRow> Rows,byte? Status)>();
        switch(request.GroupBy)
        {
            case "task": buckets=rows.GroupBy(r=>(r.ProjectId,r.TaskId)).Select(g=>(g.First().TaskName,g.ToList(),(byte?)null)).ToList();break;
            case "project": buckets=rows.GroupBy(r=>r.ProjectId).Select(g=>(g.First().ProjectName,g.ToList(),(byte?)null)).ToList();break;
            case "member": buckets=rows.GroupBy(r=>r.StaffId).Select(g=>(g.First().Assignee??"Unassigned",g.ToList(),(byte?)null)).ToList();break;
            case "phase": buckets=rows.GroupBy(r=>r.PhaseName).Select(g=>(g.Key,g.ToList(),(byte?)null)).ToList();break;
            case "status":
                var statuses=rows.GroupBy(r=>(r.ProjectId,r.TaskId))
                    .GroupBy(task=>AssessTask(task, Today).Status);
                foreach(var status in statuses)
                {
                    buckets.Add((StatusName(status.Key),status.SelectMany(task=>task).ToList(),status.Key));
                }
                break;
        }
        var groups=buckets.Select(bucket=>new {bucket.Name,bucket.Rows,bucket.Status,Stats=Statistics(bucket.Rows,deadlines)})
            .Select(g=>new{g.Name,g.Rows,g.Status,g.Stats,Value=Metric(g.Stats,request.Metric)}).ToList();
        groups=(request.Descending?groups.OrderByDescending(g=>g.Value):groups.OrderBy(g=>g.Value)).ThenBy(g=>g.Name,StringComparer.Ordinal).ToList();
        var skip=groups.Count>0&&scope.Filter.Skip>=groups.Count?0:scope.Filter.Skip;
        var page=groups.Skip(skip).Take(scope.Filter.Take).ToList();
        var links=new Dictionary<int,AtlasTaskQuery>();
        foreach(var group in page)
        foreach(var id in group.Rows.Select(r=>r.ProjectId).Distinct())
        {
            var filter=Clone(scope.Filter);
            if(request.GroupBy=="phase")filter.PhaseName=group.Name;
            if(request.GroupBy=="status"&&group.Status.HasValue) { filter.TaskStatus=group.Status; filter.MatchLevel="task"; }
            if(request.Metric=="overdueCount")filter.ExceptionKind="overdue";
            // A project card represents the full filtered result, not a probe.
            // Multiple groups in a project retain the common query scope.
            if(links.ContainsKey(id))filter=Clone(scope.Filter);
            links[id]=filter;
        }
        return Json(new{
            ResultKind="analysis",AuthoritativeAnalysis=true,Scope=request.Scope,request.GroupBy,request.Metric,
            ProjectId=scope.Projects.Count==1?(int?)scope.Projects.Keys.Single():null,
            ProjectName=scope.Projects.Count==1?scope.Projects.Values.Single():null,
            AsOfDate=DateOnly.FromDateTime(Today),TotalCount=groups.Count,Offset=skip,ReturnedCount=page.Count,
            NextOffset=skip+page.Count<groups.Count?(int?)(skip+page.Count):null,
            AggregationsCoverAllMatches=true,Summary=totals,
            Rows=page.Select(g=>new{g.Name,g.Status,g.Value,Summary=g.Stats,
                ProjectId=request.GroupBy=="project"?g.Rows.First().ProjectId:(int?)null,
                TaskId=request.GroupBy=="task"?g.Rows.First().TaskId:(int?)null}),
            Projects=links.Select(pair=>new{ProjectId=pair.Key,ProjectName=scope.Projects[pair.Key],SourceUrl=AtlasTaskLink.Create(pair.Key,pair.Value)}),
            NearestDeadlines=rows.Where(r=>r.Status is 0 or 1 or 3 && r.PlannedEnd>=Today).GroupBy(r=>(r.ProjectId,r.TaskId))
                .Select(g=>new{g.Key.ProjectId,g.First().ProjectName,g.First().TaskName,DueDate=g.Min(r=>r.PlannedEnd)})
                .OrderBy(d=>d.DueDate).Take(10)
                .Select(d=>new{d.ProjectName,d.TaskName,d.DueDate,SourceUrl=AtlasTaskLink.Create(d.ProjectId,new AtlasTaskQuery{AssigneeId=scope.Filter.AssigneeId,ReviewerId=scope.Filter.ReviewerId,TaskName=d.TaskName,OpenOnly=true})}),
            Definition="All matching work is aggregated before group pagination. taskCount counts distinct project/task pairs; openTaskCount counts tasks with a matching Not started/In progress/On hold phase. Completion/status use shared WBS rules over matching phases. Overdue uses shared whole-task delivery rules before personal/phase/date filters. Hours are recorded phase totals, not timesheet hours within the date range or remaining capacity. Missing-hour counts describe matched tasks; an effort-overrun filter excludes incomplete comparisons. Overrun hours sum positive net task differences, never other people's hours. Answer in normal Markdown, use only these results and exact links; do not scan task pages to reconstruct totals."
        });
    }

    private sealed record WorkStatistics(int TaskCount,int OpenTaskCount,int CompletedTaskCount,int OverdueCount,
        decimal? PlannedHours,decimal? ActualHours,decimal OverrunHours,int IncompleteHourTasks,int PhaseRecords,int PlannedRecords,int ActualRecords,decimal CompletionPercent);
    private static WBSProgressTaskAssessment AssessTask(IEnumerable<PhaseRow> phases, DateTime today) =>
        WBSProgressTaskRules.Assess(WBSProgressTaskFacts.FromPhases(phases.Select(phase => phase.ToDto())), today);

    private WorkStatistics Statistics(List<PhaseRow> rows,HashSet<(int,int)> deadlines)
    {
        var tasks=rows.GroupBy(r=>(r.ProjectId,r.TaskId)).ToList();
        var today = Today;
        var completed = 0;
        var incompleteHours = 0;
        var overrun = 0m;
        foreach (var task in tasks)
        {
            if (AssessTask(task, today).Status == WBSDefaults.TASK_STATUS_COMPLETED) completed++;
            if (task.Any(phase => phase.Planned is not >= 0 || phase.Actual is not >= 0)) incompleteHours++;
            else overrun += Math.Max(0, task.Sum(phase => phase.Actual!.Value - phase.Planned!.Value));
        }
        return new(tasks.Count,tasks.Count(g=>g.Any(r=>r.Status is 0 or 1 or 3)),completed,
            tasks.Count(g=>deadlines.Contains(g.Key)),
            rows.Any(r=>r.Planned.HasValue)?rows.Sum(r=>r.Planned):null,rows.Any(r=>r.Actual.HasValue)?rows.Sum(r=>r.Actual):null,
            overrun,incompleteHours,rows.Count,
            rows.Count(r=>r.Planned.HasValue),rows.Count(r=>r.Actual.HasValue),tasks.Count==0?0:decimal.Round(100m*completed/tasks.Count,1));
    }
    private static decimal? Metric(WorkStatistics s,string metric)=>metric switch {
        "openTaskCount"=>s.OpenTaskCount,"completedTaskCount"=>s.CompletedTaskCount,"overdueCount"=>s.OverdueCount,
        "plannedHours"=>s.PlannedHours,"actualHours"=>s.ActualHours,"overrunHours"=>s.OverrunHours,_=>s.TaskCount };
    private static string StatusName(byte? status)=>status switch{0=>"Not started",1=>"In progress",2=>"Completed",3=>"On hold",4=>"Cancelled",_=>"Unknown"};

    private async Task<string> AnalyzeTaskHoursSqlAsync(ApplicationDbContext db,QueryScope scope,AtlasWorkAnalysis request)
    {
        var ids=scope.Projects.Keys.ToArray();
        var phases=PhaseFilters(db.TaskDetails.AsNoTracking().Where(d=>ids.Contains(d.ProjectPhase.ProjectId)),scope.Filter);
        var groups=phases.GroupBy(d=>new{d.ProjectPhase.ProjectId,ProjectName=d.ProjectPhase.Project.Name,d.TaskId,TaskName=d.Task.Name})
            .Select(g=>new{g.Key.ProjectId,g.Key.ProjectName,g.Key.TaskId,g.Key.TaskName,PhaseRecords=g.Count(),
                ComparableRecords=g.Count(d=>d.ManHours.HasValue&&d.ActualManHours.HasValue&&d.ManHours>=0&&d.ActualManHours>=0),
                PlannedRecords=g.Count(d=>d.ManHours.HasValue),ActualRecords=g.Count(d=>d.ActualManHours.HasValue),
                PlannedHours=g.Sum(d=>d.ManHours)??0m,ActualHours=g.Sum(d=>d.ActualManHours)??0m});
        var scopeCount=await groups.CountAsync();
        var incomplete=await groups.CountAsync(g=>g.ComparableRecords!=g.PhaseRecords);
        if(scope.Filter.EffortOverrunOnly)groups=groups.Where(g=>g.ComparableRecords==g.PhaseRecords&&g.ActualHours>g.PlannedHours);
        var total=await groups.CountAsync();
        var skip=total>0&&scope.Filter.Skip>=total?0:scope.Filter.Skip;
        var ordered=request.Metric switch {
            "plannedHours"=>request.Descending?groups.OrderByDescending(g=>g.PlannedRecords>0?(decimal?)g.PlannedHours:null):groups.OrderBy(g=>g.PlannedRecords>0?(decimal?)g.PlannedHours:null),
            "actualHours"=>request.Descending?groups.OrderByDescending(g=>g.ActualRecords>0?(decimal?)g.ActualHours:null):groups.OrderBy(g=>g.ActualRecords>0?(decimal?)g.ActualHours:null),
            _=>request.Descending?groups.OrderByDescending(g=>g.ActualHours-g.PlannedHours):groups.OrderBy(g=>g.ActualHours-g.PlannedHours)};
        var page=await ordered.ThenBy(g=>g.ProjectId).ThenBy(g=>g.TaskId).Skip(skip).Take(scope.Filter.Take).ToListAsync();
        var projectCounts=await groups.GroupBy(g=>new{g.ProjectId,g.ProjectName}).Select(g=>new{g.Key.ProjectId,g.Key.ProjectName,Count=g.Count()}).ToListAsync();
        var filter=Clone(scope.Filter);filter.SortBy=request.Metric;filter.Descending=request.Descending;
        return Json(new{
            ResultKind="analysis",AuthoritativeAnalysis=true,Scope=request.Scope,request.GroupBy,request.Metric,
            ProjectId=scope.Projects.Count==1?(int?)scope.Projects.Keys.Single():null,AsOfDate=DateOnly.FromDateTime(Today),
            TotalCount=total,Offset=skip,ReturnedCount=page.Count,NextOffset=skip+page.Count<total?(int?)(skip+page.Count):null,
            AggregationsCoverAllMatches=true,RankingCoversAllMatchingAssignments=true,TasksWithIncompleteHours=incomplete,ProjectMatchCounts=projectCounts,
            Coverage=new{TasksInScope=scopeCount,TasksWithCompleteHourPairs=scopeCount-incomplete,TasksWithIncompleteHourPairs=incomplete,
                TasksExceedingPlan=request.Metric=="overrunHours"?(int?)total:null},
            Rows=page.Select(g=>new{g.ProjectId,g.ProjectName,g.TaskId,g.TaskName,
                PlannedHours=g.PlannedRecords>0?(decimal?)g.PlannedHours:null,ActualHours=g.ActualRecords>0?(decimal?)g.ActualHours:null,
                OverrunHours=g.ComparableRecords==g.PhaseRecords?(decimal?)(g.ActualHours-g.PlannedHours):null,g.PhaseRecords,
                Value=request.Metric=="plannedHours"?(g.PlannedRecords>0?(decimal?)g.PlannedHours:null):request.Metric=="actualHours"?(g.ActualRecords>0?(decimal?)g.ActualHours:null):g.ActualHours-g.PlannedHours,
                SourceUrl=AtlasTaskLink.Create(g.ProjectId,filter)}),
            Projects=page.DistinctBy(g=>g.ProjectId).Select(g=>new{g.ProjectId,g.ProjectName,SourceUrl=AtlasTaskLink.Create(g.ProjectId,filter)}),
            Definition="Complete SQL ranking across every matching project/task before paging. For overrunHours, TotalCount is the number of positive-net OVERruns, NOT all assigned tasks or all complete hour comparisons. Use Coverage for total scope and complete/incomplete comparisons; do not subtract incomplete tasks from TotalCount again. Hours include only matching phases. For overruns all matching phases must have nonnegative planned and actual hours. Overrun is total actual minus total planned, not a sum of positive phase differences. Other hour rankings show recorded totals and coverage, not capacity or timesheet hours. Use the ordered rows and exact links directly in Markdown; do not reconstruct this ranking from detail pages."
        });
    }
}
