using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using System.Security.Claims;
using System.Text.Json;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Read-only tool queries and their authorization/execution boundary.
public sealed class AtlasToolHandlers(
    IDbContextFactory<ApplicationDbContext> dbContextFactory,
    AuthenticationStateProvider authenticationStateProvider,
    IProjectService projectService,
    ITaskDetailsService taskDetailsService,
    IProjectPhaseService projectPhaseService,
    IAuditLogService auditLogService,
    IUserService userService)
{
    private readonly IDbContextFactory<ApplicationDbContext> _dbContextFactory = dbContextFactory;
    private readonly AuthenticationStateProvider _authenticationStateProvider = authenticationStateProvider;
    private readonly IProjectService _projectService = projectService;
    private readonly ITaskDetailsService _taskDetailsService = taskDetailsService;
    private readonly IProjectPhaseService _projectPhaseService = projectPhaseService;
    private readonly IAuditLogService _auditLogService = auditLogService;
    private readonly IUserService _userService = userService;
    private readonly SemaphoreSlim _toolExecutionSemaphore = new(1, 1);
    private const int MaxTaskResults = 100;
    private const int MaxHistoryResults = 50;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    internal async Task<string> GetProjectDetailsForToolAsync(
        int projectId)
    {
        await EnsureProjectAccessAsync(projectId);

        var project = await _projectService.GetProjectByIdAsync(projectId);

        if (project is null)
            return """{"error":"Project not found."}""";

        var result = new
        {
            project.Id,
            project.Name,
            project.IsActive,
            PlannedStartDate = project.PlanStartDate.ToString("yyyy-MM-dd"),
            PlannedEndDate = project.PlanEndDate.ToString("yyyy-MM-dd"),
            ActualStartDate = project.ActualStartDate?.ToString("yyyy-MM-dd"),
            ActualEndDate = project.ActualEndDate?.ToString("yyyy-MM-dd")
        };

        return JsonSerializer.Serialize(result, JsonOptions);
    }

    internal async Task<string> GetProjectTasksForToolAsync(
        int projectId, int skip = 0, int take = 100, byte? status = null,
        int? assigneeId = null, int? reviewerId = null,
        string? phaseName = null, string? taskName = null)
    {
        await EnsureProjectAccessAsync(projectId);

        var project = await _projectService.GetProjectByIdAsync(projectId);

        var taskDetails =
            await _taskDetailsService.GetTaskDetailsByProjectIdAsync(projectId);
        var page = AtlasTaskPage.Create(taskDetails, skip, take, status,
            assigneeId, reviewerId, phaseName, taskName);
        taskDetails = page.Details;

        var reviewerNames = await _userService.GetStaffNamesByIdsAsync(
            taskDetails
                .Where(t => t.InternalReviewerId.HasValue)
                .Select(t => t.InternalReviewerId!.Value));

        var assigneeNames = await _userService.GetStaffNamesByIdsAsync(
            taskDetails
                .Where(t => t.StaffId.HasValue)
                .Select(t => t.StaffId!.Value));

        await using var db =
            await _dbContextFactory.CreateDbContextAsync();

        var taskIds = taskDetails
            .Select(t => t.TaskId)
            .Distinct()
            .ToList();

        var customValues = await db.Set<TaskCustomValue>()
            .AsNoTracking()
            .Where(v => taskIds.Contains(v.TaskId))
            .Select(v => new
            {
                v.TaskId,
                v.CustomField.ProjectPhaseId,
                CustomFieldId = v.CustomField.Id,
                v.CustomField.FieldName,
                v.CustomField.DataType,
                v.CustomField.Unit,
                v.CustomField.ShowInGrid,
                v.CustomField.DisplayOrder,
                v.Value
            })
            .ToListAsync();

        // Group phase records by the actual TaskId.
        var groupedTasks = taskDetails
            .GroupBy(t => t.TaskId)
            .Select(group =>
            {
                var first = group.First();

                return new
                {
                    TaskId = group.Key,
                    TaskName = first.Task?.Name ?? "Unknown task",
                    ProjectName = project?.Name,

                    Phases = group.Select(t => new
                    {
                        TaskDetailId = t.Id,

                        PhaseName = t.ProjectPhase?.PhaseMaster?.Name
                            ?? "Unknown phase",

                        PlannedStartDate =
                            t.PlanStartDate.ToString("yyyy-MM-dd"),

                        PlannedEndDate =
                            t.PlanEndDate.ToString("yyyy-MM-dd"),

                        ActualStartDate =
                            t.ActualStartDate?.ToString("yyyy-MM-dd"),

                        ActualEndDate =
                            t.ActualEndDate?.ToString("yyyy-MM-dd"),

                        PlannedHours = t.ManHours,
                        ActualHours = t.ActualManHours,
                        // A phase without an actual end date is still open.
                        // It is not late until there is an actual end date to
                        // compare with the planned end date.
                        ScheduleVarianceDays = t.ActualEndDate.HasValue &&
                                                t.PlanEndDate != default
                            ? (int?)(t.ActualEndDate.Value.Date -
                                     t.PlanEndDate.Date).Days
                            : null,

                        StatusCode = t.TaskStatus,

                        AssigneeId = t.StaffId,

                        AssigneeName = t.StaffId.HasValue &&
                                        assigneeNames.TryGetValue(
                                            t.StaffId.Value,
                                            out var assigneeName)
                            ? assigneeName
                            : t.StaffId.HasValue
                                ? "Unknown staff"
                                : "Not assigned",

                        ReviewerId = t.InternalReviewerId,

                        ReviewerName = t.InternalReviewerId.HasValue &&
                            reviewerNames.ContainsKey(t.InternalReviewerId.Value)
                            ? reviewerNames[t.InternalReviewerId.Value]
                            : t.InternalReviewerId.HasValue
                                ? "Unknown staff"
                                : "Not assigned",

                        Remark = t.Remark,

                        CustomFields = customValues
                            .Where(v =>
                                v.TaskId == t.TaskId &&
                                v.ProjectPhaseId == t.ProjectPhaseId)
                            .OrderBy(v => v.DisplayOrder)
                            .Select(v => new
                            {
                                v.CustomFieldId,
                                v.FieldName,
                                v.DataType,
                                v.Unit,
                                v.ShowInGrid,
                                v.Value
                            })
                            .ToList()
                    }).ToList()
                };
            })
            .ToList();

        var result = new
        {
            ProjectId = projectId,
            TotalCount = page.TotalCount,
            ReturnedCount = groupedTasks.Count,
            Offset = page.Offset,
            ResultLimit = page.Limit,
            HasMore = page.HasMore,
            NextOffset = page.NextOffset,
            Tasks = groupedTasks
        };

        return JsonSerializer.Serialize(result, JsonOptions);
    }

    internal async Task<string> GetProjectPhasesForToolAsync(
        int projectId)
    {
        await EnsureProjectAccessAsync(projectId);

        var phases =
            await _projectPhaseService.GetByProjectIdAsync(projectId);

        return JsonSerializer.Serialize(
            new
            {
                ProjectId = projectId,
                Phases = phases
            },
            JsonOptions);
    }

    internal async Task<string> GetProjectHistoryForToolAsync(
        int projectId)
    {
        await EnsureProjectAccessAsync(projectId);

        var history = await _auditLogService.GetProjectHistoryAsync(
            projectId,
            skip: 0,
            take: MaxHistoryResults);

        return JsonSerializer.Serialize(
            new
            {
                ProjectId = projectId,
                ReturnedCount = history.Count,
                ResultLimit = MaxHistoryResults,
                History = history
            },
            JsonOptions);
    }

    internal async Task EnsureProjectAccessAsync(int projectId)
    {
        if (projectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(projectId));

        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;

        var staffIdValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        var teamIdValue =
            user?.FindFirst("team_id")?.Value;

        if (!int.TryParse(staffIdValue, out _))
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");

        if (!int.TryParse(teamIdValue, out var teamId))
            throw new UnauthorizedAccessException(
                "Your account does not have a valid team assignment.");

        var project =
            await _projectService.GetProjectByIdAsync(projectId);

        if (project is null || project.TeamId != teamId)
            throw new UnauthorizedAccessException(
                "The project was not found or you do not have access to it.");
    }

    internal async Task<string> GetMyProjectsForToolAsync()
    {
        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;

        var staffIdValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        var teamIdValue =
            user?.FindFirst("team_id")?.Value;

        if (!int.TryParse(staffIdValue, out _))
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");

        if (!int.TryParse(teamIdValue, out var teamId))
            throw new UnauthorizedAccessException(
                "Your account does not have a valid team assignment.");

        var projects =
            await _projectService.GetProjectsByTeamIdAsync(teamId);

        var result = projects.Select(p => new
        {
            p.Id,
            p.Name,
            PlannedStartDate = p.PlanStartDate.ToString("yyyy-MM-dd"),
            PlannedEndDate = p.PlanEndDate.ToString("yyyy-MM-dd"),
            p.IsActive
        });

        return JsonSerializer.Serialize(result, JsonOptions);
    }

    internal async Task<string> RunToolAsync(Func<Task<string>> action)
    {
        await _toolExecutionSemaphore.WaitAsync();

        try
        {
            return await action();
        }
        catch (ArgumentOutOfRangeException ex)
            when (string.Equals(ex.ParamName, "projectId", StringComparison.Ordinal))
        {
            return JsonSerializer.Serialize(
                new
                {
                    Error = "Invalid project ID. Call get_my_projects and use the exact positive project ID before retrying.",
                    RetryWithProjectLookup = true
                },
                JsonOptions);
        }
        catch (UnauthorizedAccessException ex)
        {
            return JsonSerializer.Serialize(
                new { Error = ex.Message },
                JsonOptions);
        }
        finally
        {
            _toolExecutionSemaphore.Release();
        }
    }

    internal async Task<string> GetMyTeamMembersForToolAsync()
    {
        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;

        var staffIdValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        var teamIdValue =
            user?.FindFirst("team_id")?.Value;

        if (!int.TryParse(staffIdValue, out var staffId))
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");

        if (!int.TryParse(teamIdValue, out var teamId))
            throw new UnauthorizedAccessException(
                "Your account does not have a valid team assignment.");

        await using var db =
            await _dbContextFactory.CreateDbContextAsync();

        // Confirm that the signed-in user is currently a member
        // of the team identified by their authenticated claims.
        var isCurrentMember = await db.Set<TeamMember>()
            .AsNoTracking()
            .AnyAsync(tm =>
                tm.TeamId == teamId &&
                tm.StaffId == staffId &&
                tm.IsCurrent);

        if (!isCurrentMember)
            throw new UnauthorizedAccessException(
                "You are not a current member of your assigned team.");

        var team = await db.Set<Team>()
            .AsNoTracking()
            .Where(t => t.Id == teamId)
            .Select(t => new
            {
                t.Id,
                t.Name
            })
            .SingleOrDefaultAsync();

        if (team is null)
            throw new UnauthorizedAccessException(
                "Your assigned team could not be found.");

        // Reuse the existing user service for member retrieval.
        var members = (
            await _userService.GetMembersByTeamIdAsync(teamId)
        ).ToList();

        var result = new
        {
            TeamId = team.Id,
            TeamName = team.Name,
            ReturnedCount = members.Count,
            Members = members.Select(m => new
            {
                StaffId = m.Id,
                Name = m.FullName,
                Role = m.RoleName,
                Department = m.DepartmentName
            })
        };

        return JsonSerializer.Serialize(result, JsonOptions);
    }

    internal async Task<string> GetStaffProjectsForToolAsync(int staffId)
    {
        if (staffId <= 0)
            throw new ArgumentOutOfRangeException(nameof(staffId));

        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;

        var currentStaffValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        var teamIdValue =
            user?.FindFirst("team_id")?.Value;

        if (!int.TryParse(currentStaffValue, out var currentStaffId))
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");

        if (!int.TryParse(teamIdValue, out var teamId))
            throw new UnauthorizedAccessException(
                "Your account does not have a valid team assignment.");

        // Reuse the existing service to retrieve current team members.
        var members = (
            await _userService.GetMembersByTeamIdAsync(teamId)
        ).ToList();

        // Validate the signed-in user's current team membership.
        if (!members.Any(m => m.Id == currentStaffId))
            throw new UnauthorizedAccessException(
                "You are not a current member of your assigned team.");

        // Only allow requests for members of this same team.
        var member = members.FirstOrDefault(m => m.Id == staffId);

        if (member is null)
            throw new UnauthorizedAccessException(
                "You can only view projects for current members of your own team.");

        // Reuse the existing project service.
        var staffProjects = (
            await _projectService.GetProjectsByStaffIdAsync(staffId)
        ).ToList();

        // Restrict the result to projects belonging to the user's team.
        var teamProjects = (
            await _projectService.GetProjectsByTeamIdAsync(teamId)
        ).ToList();

        var accessibleProjectIds = teamProjects
            .Select(p => p.Id)
            .ToHashSet();

        var projects = staffProjects
            .Where(p => accessibleProjectIds.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                p.Name,
                PlannedStartDate = p.PlanStartDate.ToString("yyyy-MM-dd"),
                PlannedEndDate = p.PlanEndDate.ToString("yyyy-MM-dd"),
                p.IsActive
            })
            .ToList();

        var result = new
        {
            StaffId = member.Id,
            StaffName = member.FullName,
            ReturnedCount = projects.Count,
            Projects = projects
        };

        return JsonSerializer.Serialize(result, JsonOptions);
    }

    internal async Task<string> GetStaffTasksForToolAsync(int staffId, int skip = 0, int take = 100)
    {
        if (staffId <= 0)
            throw new ArgumentOutOfRangeException(nameof(staffId));

        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;

        var currentStaffValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        var teamIdValue =
            user?.FindFirst("team_id")?.Value;

        if (!int.TryParse(currentStaffValue, out var currentStaffId))
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");

        if (!int.TryParse(teamIdValue, out var teamId))
            throw new UnauthorizedAccessException(
                "Your account does not have a valid team assignment.");

        // Validate the caller and resolve the target staff member
        // using the existing user service.
        var members = (
            await _userService.GetMembersByTeamIdAsync(teamId)
        ).ToList();

        if (!members.Any(m => m.Id == currentStaffId))
            throw new UnauthorizedAccessException(
                "You are not a current member of your assigned team.");

        var member = members.FirstOrDefault(m => m.Id == staffId);

        if (member is null)
            throw new UnauthorizedAccessException(
                "You can only view task assignments for current members " +
                "of your own team.");

        var teamProjects = (
            await _projectService.GetProjectsByTeamIdAsync(teamId)
        ).ToList();

        // Retrieve task details from the existing service.
        // StaffId means the assigned person; InternalReviewerId
        // means the reviewer. These are different relationships.
        var projectTaskDetails =
            new List<(int ProjectId, string ProjectName, List<TaskDetail> Details)>();

        foreach (var project in teamProjects)
        {
            var details =
                await _taskDetailsService.GetTaskDetailsByProjectIdAsync(
                    project.Id);

            var assignedDetails = details
                .Where(t => t.StaffId == staffId)
                .ToList();

            if (assignedDetails.Count > 0)
            {
                projectTaskDetails.Add((
                    project.Id,
                    project.Name,
                    assignedDetails));
            }
        }

        var allAssignedDetails = projectTaskDetails
            .SelectMany(p => p.Details)
            .ToList();

        var reviewerNames = await _userService.GetStaffNamesByIdsAsync(
            allAssignedDetails
                .Where(t => t.InternalReviewerId.HasValue)
                .Select(t => t.InternalReviewerId!.Value));

        var projectResults = new List<object>();
        var returnedTaskCount = 0;
        var totalCount = projectTaskDetails.Sum(p => p.Details.Select(d => d.TaskId).Distinct().Count());
        var offset = Math.Max(0, skip);
        var limit = Math.Clamp(take, 1, MaxTaskResults);
        var remainingSkip = offset;

        foreach (var project in projectTaskDetails.OrderBy(p => p.ProjectId))
        {
            var remaining = limit - returnedTaskCount;

            if (remaining <= 0)
                break;

            // Group phase records by their actual TaskId.
            var projectGroups = project.Details.GroupBy(t => t.TaskId).OrderBy(g => g.Key).ToList();
            var projectSkip = Math.Min(remainingSkip, projectGroups.Count);
            remainingSkip -= projectSkip;
            var tasks = projectGroups
                .Skip(projectSkip)
                .Take(remaining)
                .Select(group => new
                {
                    TaskId = group.Key,
                    TaskName = group.First().Task?.Name ?? "Unknown task",

                    Phases = group.Select(t => new
                    {
                        TaskDetailId = t.Id,
                        PhaseName =
                            t.ProjectPhase?.PhaseMaster?.Name ?? "Unknown phase",

                        PlannedStartDate =
                            t.PlanStartDate.ToString("yyyy-MM-dd"),
                        PlannedEndDate =
                            t.PlanEndDate.ToString("yyyy-MM-dd"),
                        ActualStartDate =
                            t.ActualStartDate?.ToString("yyyy-MM-dd"),
                        ActualEndDate =
                            t.ActualEndDate?.ToString("yyyy-MM-dd"),

                        PlannedHours = t.ManHours,
                        ActualHours = t.ActualManHours,
                        StatusCode = t.TaskStatus,

                        ReviewerName =
                            t.InternalReviewerId.HasValue &&
                            reviewerNames.TryGetValue(
                                t.InternalReviewerId.Value,
                                out var reviewerName)
                                ? reviewerName
                                : t.InternalReviewerId.HasValue
                                    ? "Unknown staff"
                                    : "Not assigned",

                        Remark = t.Remark
                    }).ToList()
                })
                .ToList();

            if (tasks.Count == 0)
                continue;

            returnedTaskCount += tasks.Count;

            projectResults.Add(new
            {
                project.ProjectId,
                project.ProjectName,
                TaskCount = tasks.Count,
                Tasks = tasks
            });
        }

        var result = new
        {
            StaffId = member.Id,
            StaffName = member.FullName,
            TotalCount = totalCount,
            ReturnedTaskCount = returnedTaskCount,
            Offset = offset,
            ResultLimit = limit,
            HasMore = offset + returnedTaskCount < totalCount,
            NextOffset = offset + returnedTaskCount < totalCount ? (int?)(offset + returnedTaskCount) : null,
            Projects = projectResults
        };

        return JsonSerializer.Serialize(result, JsonOptions);
    }
}
