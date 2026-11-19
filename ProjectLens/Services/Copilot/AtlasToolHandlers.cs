using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using System.Security.Claims;
using System.Text.Json;
using ProjectLens.Shared.Constants;
using ProjectLens.Domain.Enums;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Read-only tool queries and their authorization/execution boundary.
public sealed class AtlasToolHandlers(
    IDbContextFactory<ApplicationDbContext> dbContextFactory,
    AuthenticationStateProvider authenticationStateProvider,
    IProjectService projectService,
    ITaskDetailsService taskDetailsService,
    IProjectPhaseService projectPhaseService,
    IAuditLogService auditLogService,
    IUserService userService,
    IProjectAuthorization authorization,
    TimeProvider? clock = null, ILogger<AtlasToolHandlers>? logger = null)
{
    private readonly IDbContextFactory<ApplicationDbContext> _dbContextFactory = dbContextFactory;
    private readonly AuthenticationStateProvider _authenticationStateProvider = authenticationStateProvider;
    private readonly IProjectService _projectService = projectService;
    private readonly ITaskDetailsService _taskDetailsService = taskDetailsService;
    private readonly IProjectPhaseService _projectPhaseService = projectPhaseService;
    private readonly IAuditLogService _auditLogService = auditLogService;
    private readonly IUserService _userService = userService;
    private readonly IProjectAuthorization _authorization = authorization;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _toolExecutionSemaphore = new(1, 1);
    private const int MaxTaskResults = 100;
    private const int MaxHistoryResults = 50;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    internal async Task<string> GetProjectDetailsForToolAsync(
        int projectId)
    {
        await EnsureAtlasProjectAsync(projectId);
        await _authorization.EnsureAsync(projectId, "projects.view");

        var project = await _projectService.GetProjectByIdAsync(projectId);

        if (project is null)
            return """{"error":"Project not found."}""";

        var result = new
        {
            project.Id,
            ProjectId = projectId,
            ProjectName = project.Name,
            project.Name,
            project.IsActive,
            Status = project.Status.ToString(),
            project.ArchivedAtUtc,
            project.Remark,
            project.MemberCount,
            project.PhaseCount,
            SourceUrl = $"/projects/{projectId}",
            PlannedStartDate = project.PlanStartDate?.ToString("yyyy-MM-dd"),
            PlannedEndDate = project.PlanEndDate?.ToString("yyyy-MM-dd"),
            ActualStartDate = project.ActualStartDate?.ToString("yyyy-MM-dd"),
            ActualEndDate = project.ActualEndDate?.ToString("yyyy-MM-dd")
        };

        return JsonSerializer.Serialize(result, JsonOptions);
    }

    internal async Task<string> GetProjectTasksForToolAsync(
        int projectId, int skip = 0, int take = 100, byte? status = null,
        int? assigneeId = null, int? reviewerId = null,
        string? phaseName = null, string? taskName = null, AtlasTaskQuery? query = null)
    {
        await EnsureAtlasProjectAsync(projectId);
        await _authorization.EnsureAsync(projectId, "tasks.view");

        var project = await _projectService.GetProjectByIdAsync(projectId);

        var taskDetails =
            await _taskDetailsService.GetTaskDetailsByProjectIdAsync(projectId);
        query ??= new AtlasTaskQuery { Skip = skip, Take = take, Status = status,
            AssigneeId = assigneeId, ReviewerId = reviewerId, PhaseName = phaseName, TaskName = taskName };
        if (query.EffortOverrunOnly || query.SortBy == "overrunHours")
            await _authorization.EnsureAsync(projectId, "tasks.progress.view");
        if (!string.IsNullOrWhiteSpace(query.ExceptionKind))
        {
            await _authorization.EnsureAsync(projectId, "tasks.progress.view");
            // Validate even when this project has no tasks.
            AtlasMetrics.MatchesException(new ProjectLens.Shared.DTOs.WBSProgressTaskDTO(), query.ExceptionKind, DateTime.Today);
            var today = ExternalReviewRules.Today(_clock.GetUtcNow()).ToDateTime(TimeOnly.MinValue);
            var matchingIds = AtlasMetrics.Calculate(taskDetails, today).Tasks
                .Where(t => AtlasMetrics.MatchesException(t, query.ExceptionKind, today)).Select(t => t.TaskId).ToHashSet();
            taskDetails = taskDetails.Where(d => matchingIds.Contains(d.TaskId)).ToList();
        }
        Func<TaskDetail, bool>? customFilter = null;
        if (query.CustomFieldId is int fieldId)
        {
            await using var filterDb = await _dbContextFactory.CreateDbContextAsync();
            var field = await filterDb.ProjectPhaseCustomFields.AsNoTracking()
                .SingleOrDefaultAsync(f => f.Id == fieldId && f.ProjectPhase.ProjectId == projectId)
                ?? throw new ArgumentException("The custom field does not belong to this project. Resolve its ID with get_project_phases.");
            AtlasTaskQuery.CompareCustom(field.DataType, null, query.CustomOperator, query.CustomValue);
            var values = await filterDb.TaskCustomValues.AsNoTracking().Where(v => v.CustomFieldId == fieldId)
                .Select(v => new { v.TaskId, v.Value }).ToListAsync();
            var byTask = values.ToDictionary(v => v.TaskId, v => v.Value);
            customFilter = d => d.ProjectPhaseId == field.ProjectPhaseId && AtlasTaskQuery.CompareCustom(
                field.DataType, byTask.GetValueOrDefault(d.TaskId), query.CustomOperator, query.CustomValue);
        }
        var page = AtlasTaskPage.CreateFiltered(taskDetails, query, customFilter);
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
                    ProjectId = projectId,
                    TaskName = first.Task?.Name ?? "Unknown task",
                    ProjectName = project?.Name,

                    Phases = group.Select(t => new
                    {
                        TaskDetailId = t.Id,

                        PhaseName = t.ProjectPhase?.PhaseMaster?.Name
                            ?? "Unknown phase",

                        PlannedStartDate =
                            t.PlanStartDate?.ToString("yyyy-MM-dd"),

                        PlannedEndDate =
                            t.PlanEndDate?.ToString("yyyy-MM-dd"),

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
                                                t.PlanEndDate.HasValue && t.PlanEndDate.Value != default
                            ? (int?)(t.ActualEndDate.Value.Date -
                                     t.PlanEndDate!.Value.Date).Days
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
            ProjectName = project?.Name,
            SourceUrl = AtlasTaskLink.Create(projectId, query),
            TotalCount = page.TotalCount,
            AsOfDate = ExternalReviewRules.Today(_clock.GetUtcNow()),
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
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var fields = await db.ProjectPhaseCustomFields.AsNoTracking()
            .Where(f => f.ProjectPhase.ProjectId == projectId).OrderBy(f => f.DisplayOrder)
            .Select(f => new { f.Id, f.ProjectPhaseId, f.FieldName, f.DataType, f.Unit, f.IsRequired, f.ShowInGrid }).ToListAsync();

        return JsonSerializer.Serialize(
            new
            {
                ProjectId = projectId,
                Phases = phases,
                CustomFields = fields,
                SourceUrl = await _authorization.CanAsync(projectId, "projects.view") ? $"/projects/{projectId}" : "/task-details"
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
                History = history.Select(h => new { h.Action, At = h.ChangedAt, Actor = h.ChangedByName, Changes = AtlasDisclosurePolicy.AuditChanges(h.DisplayChangesJson ?? h.ChangesJson) })
            },
            JsonOptions);
    }

    internal async Task EnsureProjectAccessAsync(int projectId)
    {
        if (projectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(projectId));
        await EnsureAtlasProjectAsync(projectId);
        await _authorization.EnsureReadAsync(projectId);
    }

    private async Task<AtlasAccessScope> AtlasScopeAsync()
    {
        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;
        int? actor = int.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
        int? team = int.TryParse(user.FindFirst("team_id")?.Value, out var teamId) ? teamId : null;
        return await AtlasAccessScope.LoadAsync(_dbContextFactory, actor, team, user.Identity?.IsAuthenticated == true);
    }
    internal async Task<(string AccessStamp, string SignedInUserJson)> GetAtlasSessionContextAsync()
    {
        var scope = await AtlasScopeAsync();
        var parts = new List<string> { $"{scope.ActorId}:{scope.TeamId}:{scope.Administrator}" };
        foreach (var permission in new[] { "projects.view", "tasks.view", "tasks.progress.view", ExternalReviewRules.View })
            parts.Add(permission + ":" + string.Join(",", (await _authorization.GetAccessibleIdsAsync(permission, scope.Administrator ? null : scope.TeamId)).Order()));
        var stamp = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|", parts))));
        // Request-local identity comes from the validated application account, never
        // browser history, roster ordering, display-name matching or GitHub login.
        var identity = JsonSerializer.Serialize(new { StaffId = scope.ActorId, Name = AtlasDisclosurePolicy.Display(scope.ActorName) }, JsonOptions);
        return (stamp, identity);
    }
    private async Task EnsureAtlasProjectAsync(int projectId) => await (await AtlasScopeAsync()).EnsureProjectAsync(_dbContextFactory, projectId);

    internal async Task<string> GetMyProjectsForToolAsync()
    {
        var atlasScope = await AtlasScopeAsync();
        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;

        var staffIdValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;


        if (!int.TryParse(staffIdValue, out _))
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");

        var projectIds = (await _authorization.GetAccessibleIdsAsync("projects.view")).ToHashSet();
        var taskIds = (await _authorization.GetAccessibleIdsAsync("tasks.view")).ToHashSet();
        var reviewIds = (await _authorization.GetAccessibleIdsAsync(ExternalReviewRules.View)).ToHashSet();
        var progressIds = (await _authorization.GetAccessibleIdsAsync("tasks.progress.view")).ToHashSet();
        var allowedIds = projectIds.Concat(taskIds).Concat(reviewIds).Distinct().ToArray();
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var projects = await db.Projects.AsNoTracking().Where(p => allowedIds.Contains(p.Id) && (atlasScope.Administrator || p.TeamId == atlasScope.TeamId))
            .Include(p => p.Team).OrderBy(p => p.Name).ThenBy(p => p.Id).ToListAsync();
        var taskCounts = await db.TaskDetails.AsNoTracking().Where(d => taskIds.Contains(d.ProjectPhase.ProjectId))
            .GroupBy(d => d.ProjectPhase.ProjectId).Select(g => new { ProjectId = g.Key, Count = g.Select(d => d.TaskId).Distinct().Count() })
            .ToDictionaryAsync(g => g.ProjectId, g => g.Count);

        var result = projects.Select(p => new
        {
            p.Id,
            p.Name,
            p.TeamId,
            TeamName = p.Team?.Name,
            CanViewProject = projectIds.Contains(p.Id), CanViewTasks = taskIds.Contains(p.Id),
            TaskCount = taskIds.Contains(p.Id) ? (int?)taskCounts.GetValueOrDefault(p.Id) : null,
            CanViewProgress = taskIds.Contains(p.Id) && progressIds.Contains(p.Id), CanViewReviews = reviewIds.Contains(p.Id),
            Status = projectIds.Contains(p.Id) || taskIds.Contains(p.Id)
                ? (p.Status == ProjectStatus.Active && !p.IsActive ? ProjectStatus.Inactive : p.Status).ToString() : null,
            ArchivedAtUtc = projectIds.Contains(p.Id) || taskIds.Contains(p.Id) ? p.ArchivedAtUtc : null,
            SourceUrl = projectIds.Contains(p.Id) ? $"/projects/{p.Id}" : taskIds.Contains(p.Id) ? "/task-details" : "/external-review",
            PlannedStartDate = projectIds.Contains(p.Id) || taskIds.Contains(p.Id) ? p.PlanStartDate?.ToString("yyyy-MM-dd") : null,
            PlannedEndDate = projectIds.Contains(p.Id) || taskIds.Contains(p.Id) ? p.PlanEndDate?.ToString("yyyy-MM-dd") : null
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
        catch (UnauthorizedAccessException)
        {
            return JsonSerializer.Serialize(
                new { Error = AtlasAccessScope.Denied().Message },
                JsonOptions);
        }
        catch (ArgumentException ex)
        {
            return JsonSerializer.Serialize(new { Error = ex.Message, CorrectQueryAndRetry = true }, JsonOptions);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Atlas data query failed");
            return JsonSerializer.Serialize(new { Error = "The requested information could not be loaded. Try again." }, JsonOptions);
        }
        finally
        {
            _toolExecutionSemaphore.Release();
        }
    }

    internal async Task<string> GetMyTeamMembersForToolAsync()
    {
        var atlasScope = await AtlasScopeAsync();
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
        var atlasScope = await AtlasScopeAsync();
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
                Status = p.Status.ToString(),
                p.ArchivedAtUtc,
                SourceUrl = $"/projects/{p.Id}",
                PlannedStartDate = p.PlanStartDate?.ToString("yyyy-MM-dd"),
                PlannedEndDate = p.PlanEndDate?.ToString("yyyy-MM-dd"),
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
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var atlasScope = await AtlasScopeAsync();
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

        var accessibleTaskIds = await _authorization.GetAccessibleIdsAsync("tasks.view", teamId);
        await using var scopeDb = await _dbContextFactory.CreateDbContextAsync();
        var teamProjects = await scopeDb.Projects.AsNoTracking()
            .Where(p => p.TeamId == teamId && accessibleTaskIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name }).ToListAsync();

        var allowedProjectIds = teamProjects.Select(p => p.Id).ToArray();
        // Filter before materializing: never load every task in each project just
        // to discover this person's assignments. Totals cover all matching rows;
        // phase/custom-field details are loaded only for the requested task page.
        var assigned = scopeDb.TaskDetails.AsNoTracking()
            .Where(d => d.StaffId == staffId && allowedProjectIds.Contains(d.ProjectPhase.ProjectId));
        var summaries = await assigned.GroupBy(d => new { d.ProjectPhase.ProjectId, ProjectName = d.ProjectPhase.Project.Name })
            .Select(g => new {
                g.Key.ProjectId, g.Key.ProjectName,
                AssignedTasks = g.Select(d => d.TaskId).Distinct().Count(),
                OpenTasks = g.Where(d => d.TaskStatus == 0 || d.TaskStatus == 1 || d.TaskStatus == 3).Select(d => d.TaskId).Distinct().Count(),
                PlannedHours = g.Any(d => d.ManHours.HasValue) ? g.Sum(d => d.ManHours) : null,
                ActualHours = g.Any(d => d.ActualManHours.HasValue) ? g.Sum(d => d.ActualManHours) : null,
                PlannedHoursRecorded = g.Count(d => d.ManHours.HasValue),
                ActualHoursRecorded = g.Count(d => d.ActualManHours.HasValue),
                AssignedPhaseRecords = g.Count()
            }).OrderBy(g => g.ProjectId).ToListAsync();
        var totalCount = summaries.Sum(s => s.AssignedTasks);
        var offset = Math.Max(0, skip);
        if (totalCount > 0 && offset >= totalCount) offset = 0;
        var limit = Math.Clamp(take, 1, MaxTaskResults);
        var pageKeys = assigned.Select(d => new { ProjectId = d.ProjectPhase.ProjectId, d.TaskId }).Distinct()
            .OrderBy(d => d.ProjectId).ThenBy(d => d.TaskId).Skip(offset).Take(limit);
        var allAssignedDetails = await assigned.Join(pageKeys,
                d => new { ProjectId = d.ProjectPhase.ProjectId, d.TaskId }, key => key, (d, key) => d)
            .Include(d => d.Task).Include(d => d.ProjectPhase).ThenInclude(p => p.PhaseMaster).ToListAsync();
        var projectTaskDetails = allAssignedDetails.GroupBy(d => d.ProjectPhase.ProjectId)
            .Select(g => (ProjectId: g.Key, ProjectName: teamProjects.Single(p => p.Id == g.Key).Name, Details: g.ToList())).ToList();
        var today = ExternalReviewRules.Today(_clock.GetUtcNow()).ToDateTime(TimeOnly.MinValue);
        var nearestDeadlines = await assigned.Where(d => (d.TaskStatus == 0 || d.TaskStatus == 1 || d.TaskStatus == 3) && d.PlanEndDate >= today)
            .GroupBy(d => new { d.ProjectPhase.ProjectId, ProjectName = d.ProjectPhase.Project.Name, d.TaskId, TaskName = d.Task.Name })
            .Select(g => new { g.Key.ProjectId, g.Key.ProjectName, g.Key.TaskId, g.Key.TaskName, DueDate = g.Min(d => d.PlanEndDate) })
            .OrderBy(d => d.DueDate).ThenBy(d => d.ProjectId).ThenBy(d => d.TaskId).Take(10).ToListAsync();
        var pageProjectIds = projectTaskDetails.Select(p => p.ProjectId).ToArray();
        var assignedTaskIds = allAssignedDetails.Select(d => d.TaskId).Distinct().ToArray();
        var customValues = await scopeDb.TaskCustomValues.AsNoTracking()
            .Where(v => assignedTaskIds.Contains(v.TaskId) && pageProjectIds.Contains(v.CustomField.ProjectPhase.ProjectId))
            .Select(v => new { v.TaskId, v.CustomField.ProjectPhaseId, CustomFieldId = v.CustomField.Id,
                v.CustomField.FieldName, v.CustomField.DataType, v.CustomField.Unit,
                v.CustomField.ShowInGrid, v.CustomField.DisplayOrder, v.Value }).ToListAsync();

        var reviewerNames = await _userService.GetStaffNamesByIdsAsync(
            allAssignedDetails
                .Where(t => t.InternalReviewerId.HasValue)
                .Select(t => t.InternalReviewerId!.Value));

        var projectResults = new List<object>();
        var returnedTaskCount = 0;

        foreach (var project in projectTaskDetails.OrderBy(p => p.ProjectId))
        {
            var remaining = limit - returnedTaskCount;

            if (remaining <= 0)
                break;

            // Group phase records by their actual TaskId.
            var projectGroups = project.Details.GroupBy(t => t.TaskId).OrderBy(g => g.Key).ToList();
            var tasks = projectGroups
                .Take(remaining)
                .Select(group => new
                {
                    TaskId = group.Key,
                    ProjectId = project.ProjectId,
                    TaskName = group.First().Task?.Name ?? "Unknown task",
                    ProjectName = project.ProjectName,

                    Phases = group.Select(t => new
                    {
                        TaskDetailId = t.Id,
                        PhaseName =
                            t.ProjectPhase?.PhaseMaster?.Name ?? "Unknown phase",

                        PlannedStartDate =
                            t.PlanStartDate?.ToString("yyyy-MM-dd"),
                        PlannedEndDate =
                            t.PlanEndDate?.ToString("yyyy-MM-dd"),
                        ActualStartDate =
                            t.ActualStartDate?.ToString("yyyy-MM-dd"),
                        ActualEndDate =
                            t.ActualEndDate?.ToString("yyyy-MM-dd"),

                        PlannedHours = t.ManHours,
                        ActualHours = t.ActualManHours,
                        StatusCode = t.TaskStatus,
                        AssigneeId = staffId,
                        AssigneeName = member.FullName,
                        ReviewerId = t.InternalReviewerId,
                        ScheduleVarianceDays = t.ActualEndDate.HasValue && t.PlanEndDate.HasValue && t.PlanEndDate.Value != default
                            ? (int?)(t.ActualEndDate.Value.Date - t.PlanEndDate!.Value.Date).Days : null,
                        CustomFields = customValues.Where(v => v.TaskId == t.TaskId && v.ProjectPhaseId == t.ProjectPhaseId)
                            .OrderBy(v => v.DisplayOrder).Select(v => new { v.CustomFieldId, v.FieldName, v.DataType, v.Unit, v.ShowInGrid, v.Value }).ToList(),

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
                SourceUrl = AtlasTaskLink.Create(project.ProjectId, new AtlasTaskQuery { AssigneeId = staffId }),
                TaskCount = tasks.Count,
                Tasks = tasks
            });
        }

        var result = new
        {
            StaffId = member.Id,
            StaffName = member.FullName,
            TotalCount = totalCount,
            AsOfDate = ExternalReviewRules.Today(_clock.GetUtcNow()),
            SourceUrl = "/task-details",
            ReturnedTaskCount = returnedTaskCount,
            Offset = offset,
            ResultLimit = limit,
            HasMore = offset + returnedTaskCount < totalCount,
            NextOffset = offset + returnedTaskCount < totalCount ? (int?)(offset + returnedTaskCount) : null,
            TotalOpenAssignedTasks = summaries.Sum(s => s.OpenTasks),
            ProjectSummaries = summaries.Select(s => new {
                s.ProjectId, s.ProjectName, s.AssignedTasks, s.OpenTasks, s.PlannedHours, s.ActualHours,
                s.PlannedHoursRecorded, s.ActualHoursRecorded, s.AssignedPhaseRecords,
                SourceUrl = AtlasTaskLink.Create(s.ProjectId, new AtlasTaskQuery { AssigneeId = staffId }),
                OpenTasksSourceUrl = AtlasTaskLink.Create(s.ProjectId, new AtlasTaskQuery { AssigneeId = staffId, OpenOnly = true }) }),
            NearestDeadlines = nearestDeadlines.Select(d => new {
                d.ProjectId, d.ProjectName, d.TaskId, d.TaskName, DueDate = d.DueDate?.ToString("yyyy-MM-dd"),
                SourceUrl = AtlasTaskLink.Create(d.ProjectId, new AtlasTaskQuery { AssigneeId = staffId, OpenOnly = true,
                    TaskName = d.TaskName, DateField = "plannedEnd", Start = d.DueDate?.ToString("yyyy-MM-dd"), End = d.DueDate?.ToString("yyyy-MM-dd") }) }),
            SummaryDefinition = "Project summaries and open counts cover ALL assigned tasks, independently of paging. Open means an assigned Not started, In progress or On hold phase. Count each project/task once. Hours are recorded totals for assigned phase records, not capacity or time worked within a date range; missing hours remain unknown. Nearest deadlines are the earliest future saved end dates of open assigned phases, not full-task delivery assessments. Use these summaries directly; do not fetch further task pages to calculate totals or nearest deadlines.",
            Projects = projectResults
        };
        logger?.LogInformation("Atlas staff assignment query completed in {ElapsedMs} ms for {ProjectCount} projects and {TotalTasks} assigned tasks; returned {PageTasks} task details", elapsed.ElapsedMilliseconds, summaries.Count, totalCount, returnedTaskCount);
        return JsonSerializer.Serialize(result, JsonOptions);
    }
}
