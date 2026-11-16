using GitHub.Copilot;
using Microsoft.Extensions.AI;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal static class AtlasToolRegistry
{
    internal static List<AIFunctionDeclaration> Create(AtlasToolHandlers handlers,AtlasInsightsTools? insights=null,AtlasConversationContext? context=null)
        => CreateWithLinks(handlers,insights,context,null);

    internal static List<AIFunctionDeclaration> CreateWithLinks(AtlasToolHandlers handlers,AtlasInsightsTools? insights,AtlasConversationContext? context,AtlasResultLinks? links)
    {
        var tools=new List<AIFunctionDeclaration>();var calls=0;
        async Task<string> Run(string name,object arguments,Func<Task<string>> query)
        {
            var result=await handlers.RunToolAsync(async()=>{
                if(Interlocked.Increment(ref calls)>20)throw new ArgumentException("Please narrow the request to fewer scopes or questions.");
                var value=await query();context?.Observe(name,arguments,value);return value;
            });
            var modelResult=context is null?AtlasDisclosurePolicy.MinimizeToolData(result):AtlasModelToolResult.ForModel(name,result);
            return links?.ForModel(modelResult)??modelResult;
        }
        var options=new CopilotToolOptions{SkipPermission=true};
        tools.Add(CopilotTool.DefineTool(()=>Run("get_my_projects",new{},handlers.GetMyProjectsForToolAsync),options,new AIFunctionFactoryOptions{
            Name="get_my_projects",Description="Resolve project names within the signed-in account's access. This is accessible-project discovery, not personal project membership or task data. Use returned internal references only as arguments, never in visible text."}));
        tools.Add(CopilotTool.DefineTool((int projectId)=>Run("get_project_details",new{projectId},()=>handlers.GetProjectDetailsForToolAsync(projectId)),options,new AIFunctionFactoryOptions{
            Name="get_project_details",Description="Read one authorized project's metadata, lifecycle, dates and remarks. Resolve an ambiguous name with get_my_projects; never guess a project."}));
        tools.Add(CopilotTool.DefineTool((int projectId)=>Run("get_project_phases",new{projectId},()=>handlers.GetProjectPhasesForToolAsync(projectId)),options,new AIFunctionFactoryOptions{
            Name="get_project_phases",Description="Read authorized phase names and typed custom-field definitions. Resolve a custom-field reference here before filtering it in query_tasks or analyze_work."}));
        tools.Add(CopilotTool.DefineTool((int projectId,string category,string action,string? start,string? end,int? actorId,int skip,int take)=>
            Run("get_project_history",new{projectId,category,action,start,end,actorId,skip,take},()=>insights is null?handlers.GetProjectHistoryForToolAsync(projectId):insights.GetHistoryAsync(projectId,category,action,start,end,actorId,skip,take)),options,new AIFunctionFactoryOptions{
                Name="get_project_history",Description="Read recorded changes. category: All, Timeline, Status, Name, Members, Phases, Lifecycle; action: All, Create, Update, Delete. Optional inclusive yyyy-MM-dd dates and actorId. Page with skip/take and returned NextOffset. History does not automatically prove a cause."}));
        tools.Add(CopilotTool.DefineTool(()=>Run("get_my_team_members",new{},handlers.GetMyTeamMembersForToolAsync),options,new AIFunctionFactoryOptions{
            Name="get_my_team_members",Description="Resolve named current teammates and roles within the caller's team. No lookup is needed for me/my: work-query scopes resolve the signed-in person on the server. Cannot retrieve arbitrary teams."}));
        tools.Add(CopilotTool.DefineTool((int staffId)=>Run("get_staff_projects",new{staffId},()=>handlers.GetStaffProjectsForToolAsync(staffId)),options,new AIFunctionFactoryOptions{
            Name="get_staff_projects",Description="Read actual project membership for a current teammate. For my assigned projects use the server-verified StaffId without a roster lookup. Membership differs from accessible projects and from task ownership; a member can have no tasks."}));
        if(insights is null)return tools;
        tools.Add(CopilotTool.DefineTool((AtlasWorkRequest query)=>Run("query_tasks",new{query},()=>insights.WorkQueries.SearchAsync(query)),options,new AIFunctionFactoryOptions{
            Name="query_tasks",Description="Search/list tasks or named task details using ONE composable query across authorized projects. Scope: me (default; server resolves assignee), my_reviews (server resolves reviewer), team, accessible, or projects (requires ProjectIds). ProjectIds optionally narrows any scope. Filter combines phase Status 0..4, rolled-up TaskStatus 0..4, OpenOnly (0/1/3), AssigneeId, ReviewerId, exact PhaseName, TaskName contains, inclusive Start/End yyyy-MM-dd with DateField plannedStart/plannedEnd/actualStart/actualEnd, and typed CustomFieldId/CustomOperator/CustomValue. ExceptionKind overdue/deliveredLate/upcoming/overrun/unassessed uses shared whole-task WBS rules; EffortOverrunOnly means complete recorded matching-phase net hours above plan. SortBy taskId/name/plannedEnd/actualEnd/plannedHours/actualHours/overrunHours and Descending. Skip=0 Take=10 initially; NextOffset continues exactly the same query. TotalCount covers all matching distinct project/tasks; a detail page is never a global summary. Returned links preserve filters. For counts, briefings, comparisons and rankings use analyze_work, not detail-page scans."}));
        tools.Add(CopilotTool.DefineTool((AtlasWorkAnalysis query)=>Run("analyze_work",new{query},()=>insights.WorkQueries.AnalyzeAsync(query)),options,new AIFunctionFactoryOptions{
            Name="analyze_work",Description="Complete summaries, counts, comparisons and rankings using the SAME Scope/ProjectIds/Filter as query_tasks. GroupBy: task, project, member, status, phase. Metric: taskCount, openTaskCount, completedTaskCount, overdueCount, plannedHours, actualHours, overrunHours. Descending sets rank direction; Filter.Skip/Take page groups AFTER complete aggregation. For largest personal overruns use Scope=me, GroupBy=task, Metric=overrunHours; no project/member lookup is needed. For most unfinished work by project/member use openTaskCount with that GroupBy and team/accessible scope. For personal briefings group by project: Summary and each row include open counts, recorded hours and completion, plus nearest assigned deadlines. Scope=my_reviews analyzes review assignments. ProjectIds can compare multiple resolved projects in one call. Status/completion use shared WBS rules, never schedule elapsed. Overrun rankings exclude incomplete comparisons; missing hours are not zero. Results are authoritative analysis in normal Markdown, not task_list JSON; use exact result links. Do not fetch task pages or loop projects/members to reconstruct totals. No timesheets, capacity, inferred delay causes or arbitrary SQL are supported."}));
        tools.Add(CopilotTool.DefineTool((int projectId,int skip,int take)=>Run("get_project_members",new{projectId,skip,take},()=>insights.GetProjectMembersAsync(projectId,skip,take)),options,new AIFunctionFactoryOptions{
            Name="get_project_members",Description="Read active authorized project membership, including members with no tasks. Task counts require task-view access. Exact member count and pagination."}));
        tools.Add(CopilotTool.DefineTool((int teamId,string start,string end,int skip,int take)=>Run("get_team_workload",new{teamId,start,end,skip,take},()=>insights.GetTeamWorkloadAsync(teamId,start,end,skip,take)),options,new AIFunctionFactoryOptions{
            Name="get_team_workload",Description="Read assigned phase hours for schedules OVERLAPPING an inclusive date interval. teamId=0 resolves the current team. This schedule-overlap report is not timesheet hours, capacity or a productivity grade. For task counts and rankings without overlap semantics use analyze_work."}));
        tools.Add(CopilotTool.DefineTool((int projectId,string start,string end,string search,int skip,int take)=>Run("get_external_reviews",new{projectId,start,end,search,skip,take},()=>insights.GetExternalReviewsAsync(projectId,start,end,search,skip,take)),options,new AIFunctionFactoryOptions{
            Name="get_external_reviews",Description="Read authorized external-review findings within inclusive yyyy-MM-dd dates and optional search, with exact count and paging. Never infer unrecorded severity or resolution."}));
        tools.Add(CopilotTool.DefineTool((int projectId,string start,string end,string interval)=>Run("get_review_summary",new{projectId,start,end,interval},()=>insights.GetReviewSummaryAsync(projectId,start,end,interval)),options,new AIFunctionFactoryOptions{
            Name="get_review_summary",Description="Complete recorded external-review totals grouped in Weekly or Monthly periods for inclusive dates. Use this instead of counting finding pages."}));
        tools.Add(CopilotTool.DefineTool((int projectId,string start,string end,decimal? manHours)=>Run("get_project_calendar",new{projectId,start,end,manHours},()=>insights.GetProjectCalendarAsync(projectId,start,end,manHours)),options,new AIFunctionFactoryOptions{
            Name="get_project_calendar",Description="Read authorized working hours, days off, holidays/events and calculate schedule hours for an inclusive date range. Optional manHours calculates an end date. No dates/settings are changed."}));
        return tools;
    }
    internal static string GetStatus(string? toolName)=>toolName switch{
        "query_tasks"=>"Finding matching tasks…","analyze_work"=>"Calculating complete work metrics…",
        "get_my_projects"=>"Resolving projects…","get_my_team_members"=>"Resolving team members…",
        "get_project_history"=>"Reading recorded changes…","get_project_calendar"=>"Checking working days and events…",
        "get_external_reviews" or "get_review_summary"=>"Reading external review records…",_=>"Reading authorized project information…"};
}
