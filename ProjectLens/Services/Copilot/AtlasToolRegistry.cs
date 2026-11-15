using GitHub.Copilot;
using Microsoft.Extensions.AI;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Tool names, descriptions, parameter schemas, bindings, and progress labels.
internal static class AtlasToolRegistry
{
    // All tools are registered here and are available in both chat modes.
    internal static List<AIFunctionDeclaration> Create(AtlasToolHandlers handlers, AtlasInsightsTools? insights = null,
        AtlasConversationContext? context = null)
    {
        var tools = new List<AIFunctionDeclaration>();
        var calls = 0;
        async Task<string> Run(string name, object arguments, Func<Task<string>> query)
        {
            return await handlers.RunToolAsync(async () =>
            {
                if (Interlocked.Increment(ref calls) > 30) throw new ArgumentException("Please narrow the request to one project or question.");
                var result = await query();
                context?.Observe(name, arguments, result);
                return context is null ? result : AtlasModelToolResult.ForModel(name, result);
            });
        }

        tools.Add(CopilotTool.DefineTool(
            () => Run("get_my_projects", new { }, handlers.GetMyProjectsForToolAsync),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_my_projects",

                Description =
                    "Lists projects accessible to the signed-in user. Returns project IDs, " +
                    "names, planned start and end dates, and active status. " +
                    "Use this tool to resolve a project name to its exact project ID. " +
                    "It does not return task records or identify personal project assignments. " +
                    "For projects assigned to me, use get_staff_projects with the server-verified signed-in StaffId."

            }));

        tools.Add(CopilotTool.DefineTool(
            (int projectId) => Run("get_project_details", new { projectId }, () => handlers.GetProjectDetailsForToolAsync(projectId)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_project_details",
                Description =
                    "Gets details for a project by ID. Use a project ID " +
                    "returned by get_my_projects or supplied by the user."
            }));

        tools.Add(CopilotTool.DefineTool(
            (int projectId, AtlasTaskQuery query) => Run("get_project_tasks", new { projectId, query }, () =>
                    handlers.GetProjectTasksForToolAsync(projectId, query: query)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_project_tasks",

                Description =
                    "Counts ALL matching distinct tasks and gets a page of up to 100 task records. " +
                    "Pass projectId and a query object. Use query.skip=0 and query.take=10 initially, unless a different batch size is requested (maximum 100). " +
                    "Continue with query.skip=NextOffset and preserve all query filters. Leave unused filters null. " +
                    "query.start/end are inclusive yyyy-MM-dd dates; dateField is plannedStart, plannedEnd, actualStart, or actualEnd. " +
                    "query.exceptionKind optionally selects overdue, deliveredLate, upcoming, overrun or unassessed using shared task-progress rules; requires progress permission. " +
                    "sortBy: taskId, name, plannedEnd, actualEnd, plannedHours, actualHours; descending selects direction. " +
                    "customFieldId must come from get_project_phases; customOperator is eq, gt, gte, lt, lte, contains, empty; customValue uses the field's data type. " +
                    "Status codes: 0 not started, 1 in progress, 2 completed, 3 on hold, 4 cancelled. " +
                    "Resolve assignee/reviewer IDs with team tools. phaseName is an exact name; taskName is a name search. " +
                    "TotalCount is the full matching count, NOT ReturnedCount. Records include " +
                    "task names, phase names, planned and actual dates, planned and " +
                    "actual workload, status codes, internal reviewer IDs, remarks, " +
                    "assignee IDs and assignee names, and calculated schedule variance. " +
                    "Use for task-list and task-detail " +
                    "requests, and when task data is needed to support a project " +
                    "summary or delay analysis. This tool does not itself determine " +
                    "the required response format."

            }));

        tools.Add(CopilotTool.DefineTool(
            (int projectId) => Run("get_project_phases", new { projectId }, () => handlers.GetProjectPhasesForToolAsync(projectId)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_project_phases",
                Description =
                    "Gets the phases configured for an accessible project."
            }));

        tools.Add(CopilotTool.DefineTool(
            (int projectId, string category, string action, string? start, string? end, int? actorId, int skip, int take) =>
                Run("get_project_history", new { projectId, category, action, start, end, actorId, skip, take }, () =>
                    insights is null ? handlers.GetProjectHistoryForToolAsync(projectId) : insights.GetHistoryAsync(projectId, category, action, start, end, actorId, skip, take)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_project_history",
                Description =
                    "Gets a filtered history page and exact total. category: All, Timeline, Status, Name, Members, Phases, Lifecycle (archive/restore). " +
                    "action: All, Create, Update, Delete. Optional start/end yyyy-MM-dd business dates and actorId. " +
                    "Use skip=0, take=50 initially; preserve filters and use NextOffset for older events."
            }));

        tools.Add(CopilotTool.DefineTool(
            () => Run("get_my_team_members", new { }, handlers.GetMyTeamMembersForToolAsync),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_my_team_members",
                Description =
                    "Lists the current members of the signed-in user's own " +
                    "team. Returns team name, staff names, roles, and " +
                    "departments. Use this tool for questions about the user's " +
                    "own teammates. Do not use it to retrieve arbitrary teams."
            }));

        tools.Add(CopilotTool.DefineTool(
            (int staffId) => Run("get_staff_projects", new { staffId },
                () => handlers.GetStaffProjectsForToolAsync(staffId)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_staff_projects",
                Description =
                    "Lists projects assigned to a staff member who is a " +
                    "current member of the signed-in user's team. Returns " +
                    "project IDs, names, planned dates, and active status. " +
                    "For me/my, use the server-verified signed-in StaffId directly without a roster lookup. " +
                    "For a named teammate, first call get_my_team_members to find the exact staff ID. " +
                    "Only projects belonging to the signed-in user's team " +
                    "are returned."
            }));

        tools.Add(CopilotTool.DefineTool(
            (int staffId, int skip, int take) => Run("get_staff_tasks", new { staffId, skip, take },
                () => handlers.GetStaffTasksForToolAsync(staffId, skip, take)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_staff_tasks",
                Description =
                    "Lists task and phase assignments for a current member " +
                    "of the signed-in user's team. Uses TaskDetail.StaffId " +
                    "to identify the assigned person, not InternalReviewerId. " +
                    "Returns project names, task names, assigned phases, " +
                    "dates, workload, statuses, and reviewer names. " +
                    "For me/my, use the server-verified signed-in StaffId directly without a roster lookup. " +
                    "For a named teammate, call get_my_team_members first to resolve the exact staff ID. " +
                    "Returns complete ProjectSummaries, TotalOpenAssignedTasks and the ten NearestDeadlines across ALL assignments, plus a bounded task page. " +
                    "For personal briefings, unfinished-work summaries, recorded hours or nearest deadlines, call once and use these aggregates; do not scan pages to calculate totals. " +
                    "Use skip=0, take=10 initially " +
                    "or the requested smaller size; continue using NextOffset."
            }));

        if (insights is not null)
        {
            var options = new CopilotToolOptions { SkipPermission = true };
            tools.Add(CopilotTool.DefineTool((int projectId) => Run("get_project_progress", new { projectId },
                () => insights.GetProjectProgressAsync(projectId)), options, new AIFunctionFactoryOptions {
                    Name = "get_project_progress", Description = "Complete project/phase task counts, completion percentage, recorded planned/actual hours, and deadline assessments. Uses ALL tasks and shared WBS rules, not a detail page. Requires task and progress permissions." }));
            tools.Add(CopilotTool.DefineTool((int projectId, string kind, int skip, int take) => Run("get_task_exceptions", new { projectId, kind, skip, take },
                () => insights.GetTaskExceptionsAsync(projectId, kind, skip, take)), options, new AIFunctionFactoryOptions {
                    Name = "get_task_exceptions", Description = "Find overdue open work, deliveredLate completed work, upcoming (next 7 days), overrun (man-hours), or unassessed tasks using WBS rules. Exact counts and paging for analysis. For full task-list cards/tables use get_project_tasks with query.exceptionKind instead." }));
            tools.Add(CopilotTool.DefineTool((int projectId, int skip, int take) => Run("get_project_members", new { projectId, skip, take },
                () => insights.GetProjectMembersAsync(projectId, skip, take)), options, new AIFunctionFactoryOptions {
                    Name = "get_project_members", Description = "Lists active project members, including those with no assigned tasks. Task counts are included only when task-view permission is granted. Exact total and paging." }));
            tools.Add(CopilotTool.DefineTool((int teamId, string start, string end, int skip, int take) => Run("get_team_workload", new { teamId, start, end, skip, take },
                () => insights.GetTeamWorkloadAsync(teamId, start, end, skip, take)), options, new AIFunctionFactoryOptions {
                    Name = "get_team_workload", Description = "Recorded task assignments and phase-hour totals by current team member for planned schedules overlapping start/end yyyy-MM-dd. teamId=0 means current team. Only task/progress-authorized projects; paged members. Does not measure available capacity, time worked in the interval, or productivity." }));
            tools.Add(CopilotTool.DefineTool((int teamId, int projectId, int take, int deadlinesPerMember) => Run("get_team_open_assignments", new { teamId, projectId, take, deadlinesPerMember },
                () => insights.GetTeamOpenAssignmentsAsync(teamId, projectId, take, deadlinesPerMember)), options, new AIFunctionFactoryOptions {
                    Name = "get_team_open_assignments", Description = "FIRST CHOICE for who has the most assigned open tasks and their upcoming deadlines. One compact server-calculated ranking across ALL dates with full counts and nearest assigned-phase deadlines. Use teamId=0, projectId=0 for the current team, take=10, deadlinesPerMember=5. No project/member lookup is needed for a team-wide question. Optional positive projectId restricts to one authorized project. Do not fetch individual staff task pages to calculate this ranking. Excludes archived projects; requires task/progress permissions." }));
            tools.Add(CopilotTool.DefineTool((int projectId, string start, string end, string search, int skip, int take) => Run("get_external_reviews", new { projectId, start, end, search, skip, take },
                () => insights.GetExternalReviewsAsync(projectId, start, end, search, skip, take)), options, new AIFunctionFactoryOptions {
                    Name = "get_external_reviews", Description = "Read external review findings for a project and inclusive yyyy-MM-dd date range, optional search text, exact total and paging. Requires externalreviews.view. Does not expose edit tokens." }));
            tools.Add(CopilotTool.DefineTool((int projectId, string start, string end, string interval) => Run("get_review_summary", new { projectId, start, end, interval },
                () => insights.GetReviewSummaryAsync(projectId, start, end, interval)), options, new AIFunctionFactoryOptions {
                    Name = "get_review_summary", Description = "Full finding/task/member totals and category counts in Weekly or Monthly periods for inclusive yyyy-MM-dd dates. Uses the existing review reporting service. No finding-resolution/severity data is available." }));
            tools.Add(CopilotTool.DefineTool((int projectId, string start, string end, decimal? manHours) => Run("get_project_calendar", new { projectId, start, end, manHours },
                () => insights.GetProjectCalendarAsync(projectId, start, end, manHours)), options, new AIFunctionFactoryOptions {
                    Name = "get_project_calendar", Description = "Read project hours-per-day, working-day/holiday exceptions and calculate schedule hours using current calendar rules. Inclusive yyyy-MM-dd dates up to a year; optional manHours calculates an end date. No settings or dates are saved." }));
            tools.Add(CopilotTool.DefineTool((int firstProjectId, int secondProjectId) => Run("compare_projects", new { firstProjectId, secondProjectId },
                () => insights.CompareProjectsAsync(firstProjectId, secondProjectId)), options, new AIFunctionFactoryOptions {
                    Name = "compare_projects", Description = "Compare complete progress metrics for two authorized projects using identical WBS rules and business date. Includes source links and missing-data information." }));
        }
        return tools;
    }

    internal static string GetStatus(string? toolName)
    {
        return toolName switch
        {
            "get_my_projects" => "Resolving the project…",
            "get_project_details" => "Reading project details…",
            "get_project_phases" => "Reading project phases…",
            "get_project_tasks" => "Reading task and phase records…",
            "get_project_history" => "Reviewing project history…",
            "get_my_team_members" => "Checking team members…",
            "get_staff_projects" => "Reviewing member projects…",
            "get_staff_tasks" => "Reviewing member assignments…",
            "get_project_progress" or "compare_projects" => "Calculating complete project metrics…",
            "get_task_exceptions" => "Checking delivery and effort exceptions…",
            "get_external_reviews" or "get_review_summary" => "Reading external review records…",
            "get_project_calendar" => "Checking working calendar rules…",
            "get_team_open_assignments" => "Summarizing open assignments and deadlines…",
            "get_project_members" or "get_team_workload" => "Checking authorized assignments…",
            _ when string.IsNullOrWhiteSpace(toolName) => "Reviewing project data…",
            _ => "Reviewing project information…"
        };
    }
}
