using GitHub.Copilot;
using Microsoft.Extensions.AI;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Tool names, descriptions, parameter schemas, bindings, and progress labels.
internal static class AtlasToolRegistry
{
    // All tools are registered here and are available in both chat modes.
    internal static List<AIFunctionDeclaration> Create(AtlasToolHandlers handlers)
    {
        var tools = new List<AIFunctionDeclaration>();

        tools.Add(CopilotTool.DefineTool(
            () => handlers.RunToolAsync(handlers.GetMyProjectsForToolAsync),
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
                    "It does not return task records."

            }));

        tools.Add(CopilotTool.DefineTool(
            (int projectId) => handlers.RunToolAsync(() => handlers.GetProjectDetailsForToolAsync(projectId)),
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
            (int projectId, int skip, int take, byte? status, int? assigneeId,
                int? reviewerId, string? phaseName, string? taskName) => handlers.RunToolAsync(() =>
                    handlers.GetProjectTasksForToolAsync(projectId, skip, take, status,
                        assigneeId, reviewerId, phaseName, taskName)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_project_tasks",

                Description =
                    "Counts ALL matching distinct tasks and gets a page of up to 100 task records. " +
                    "Use skip=0 and take=100 initially, or take=10 when asked for 10. " +
                    "For another page use the previous NextOffset as skip. Leave unused filters null. " +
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
            (int projectId) => handlers.RunToolAsync(() => handlers.GetProjectPhasesForToolAsync(projectId)),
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
            (int projectId) => handlers.RunToolAsync(() => handlers.GetProjectHistoryForToolAsync(projectId)),
            toolOptions: new CopilotToolOptions
            {
                SkipPermission = true
            },
            factoryOptions: new AIFunctionFactoryOptions
            {
                Name = "get_project_history",
                Description =
                    "Gets up to 50 audit history records for an accessible " +
                    "project. Use to investigate changes and possible delays."
            }));

        tools.Add(CopilotTool.DefineTool(
            () => handlers.RunToolAsync(handlers.GetMyTeamMembersForToolAsync),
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
            (int staffId) => handlers.RunToolAsync(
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
                    "First call get_my_team_members to find the exact staff ID. " +
                    "Only projects belonging to the signed-in user's team " +
                    "are returned."
            }));

        tools.Add(CopilotTool.DefineTool(
            (int staffId, int skip, int take) => handlers.RunToolAsync(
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
                    "Call get_my_team_members first to resolve the exact staff ID. " +
                    "Returns the full TotalCount and a bounded page. Use skip=0, take=100 initially " +
                    "or the requested smaller size; continue using NextOffset."
            }));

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
            _ when string.IsNullOrWhiteSpace(toolName) => "Reviewing project data…",
            _ => $"Running {toolName}…"
        };
    }
}
