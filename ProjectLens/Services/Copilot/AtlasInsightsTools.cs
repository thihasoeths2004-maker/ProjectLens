using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Read-only business queries. Every entry point checks its own module/project scope.
public sealed partial class AtlasInsightsTools(
    IDbContextFactory<ApplicationDbContext> factory, IProjectAuthorization authorization,
    IPermissionService permissions, ICurrentUserService currentUser,
    ITaskDetailsService tasks, IUserService users, IExternalReviewService reviews,
    IWorkingCalendarService calendar, ISystemSettingService settings, TimeProvider clock, AtlasWorkQueryService? workQueries = null)
{
    internal AtlasWorkQueryService WorkQueries => workQueries ?? new(factory,permissions,currentUser,clock);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private DateOnly Today => ExternalReviewRules.Today(clock.GetUtcNow());
    private string Json(object value) => JsonSerializer.Serialize(value, JsonOptions);
    private static string Source(int projectId) => $"/projects/{projectId}";
    private async Task<string> TaskSource(int projectId) => await authorization.CanAsync(projectId, "projects.view")
        ? Source(projectId) : "/task-details";
    private static DateOnly Day(string value) => DateOnly.FromDateTime(AtlasTaskQuery.Day(value)
        ?? throw new ArgumentException("Provide a date in yyyy-MM-dd format."));
    private static void ValidateRange(DateOnly from, DateOnly to)
    {
        try { ExternalReviewRules.ValidateRange(from, to); }
        catch (InvalidOperationException) { throw new ArgumentException("Choose a valid start/end date range of up to 24 months."); }
    }
    private async Task<int> Actor()
    {
        var id = await currentUser.GetUserIdAsync();
        if (!await currentUser.IsAuthenticatedAsync() || id is null or <= 0)
            throw new UnauthorizedAccessException("Sign in before querying Atlas.");
        return (await AtlasAccessScope.LoadAsync(factory, currentUser)).ActorId;
    }
    private async Task ProjectAccessAsync(int projectId, string permission)
    {
        var scope = await AtlasAccessScope.LoadAsync(factory, currentUser);
        await scope.EnsureProjectAsync(factory, projectId);
        await authorization.EnsureAsync(projectId, permission);
    }
    private async Task ProgressAccess(int projectId)
    {
        await ProjectAccessAsync(projectId, "tasks.view");
        await authorization.EnsureAsync(projectId, "tasks.progress.view");
    }

    internal async Task<string> GetProjectProgressAsync(int projectId)
    {
        await ProgressAccess(projectId);
        var rows = await tasks.GetTaskDetailsByProjectIdAsync(projectId);
        var summary = AtlasMetrics.Calculate(rows, Today.ToDateTime(TimeOnly.MinValue));
        await using var db = await factory.CreateDbContextAsync();
        var projectName = await db.Projects.Where(p => p.Id == projectId).Select(p => p.Name).SingleAsync();
        var phases = await db.ProjectPhases.AsNoTracking().Where(p => p.ProjectId == projectId)
            .Select(p => new { p.Id, p.PhaseMaster.Name }).ToListAsync();
        return Json(new { ProjectId = projectId, ProjectName = projectName, AsOfDate = Today, SourceUrl = await TaskSource(projectId),
            Counts = summary.Overall, Hours = AtlasMetrics.Hours(rows),
            Phases = phases.Select(p => new { p.Id, p.Name,
                Counts = summary.Phases.FirstOrDefault(s => s.ProjectPhaseId == p.Id)?.Counts ?? new WBSProgressCountsDTO() }),
            CompletionDefinition = "Completed tasks divided by distinct tasks using WBS task-status rules. This is not schedule elapsed.",
            DeadlineDefinition = "Uses saved delivery dates for completed work and the business date for eligible in-progress work. Missing evidence is unassessed." });
    }

    internal async Task<string> GetTaskExceptionsAsync(int projectId, string kind, int skip, int take)
    {
        await ProgressAccess(projectId);
        if (string.IsNullOrWhiteSpace(kind) || !new[] { "overdue", "deliveredlate", "overrun", "upcoming", "unassessed" }.Contains(kind.ToLowerInvariant()))
            throw new ArgumentException("Exception kind must be overdue, deliveredLate, overrun, upcoming, or unassessed.");
        var rows = await tasks.GetTaskDetailsByProjectIdAsync(projectId);
        var today = Today.ToDateTime(TimeOnly.MinValue);
        var names = await users.GetStaffNamesByIdsAsync(rows.Where(d => d.StaffId.HasValue).Select(d => d.StaffId!.Value));
        var summary = AtlasMetrics.Calculate(rows, today, names);
        var matches = summary.Tasks.Where(t => AtlasMetrics.MatchesException(t, kind, today))
            .OrderBy(AtlasMetrics.SavedPlannedDelivery).ThenBy(t => t.TaskId).ToList();
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        if (matches.Count > 0 && skip >= matches.Count) skip = 0;
        var page = matches.Skip(skip).Take(take).ToList();
        await using var db = await factory.CreateDbContextAsync();
        var projectName = await db.Projects.Where(p => p.Id == projectId).Select(p => p.Name).SingleAsync();
        return Json(new { ProjectId = projectId, ProjectName = projectName, AsOfDate = Today, Kind = kind,
            TotalCount = matches.Count, Offset = skip, ReturnedCount = page.Count,
            NextOffset = skip + page.Count < matches.Count ? (int?)(skip + page.Count) : null,
            HasMore = skip + page.Count < matches.Count, SourceUrl = AtlasTaskLink.Create(projectId, new AtlasTaskQuery { ExceptionKind = kind, SortBy = "plannedEnd" }),
            Tasks = page.Select(t => new { t.TaskId, t.TaskName, t.Status, t.IsDeadlineOverdue, t.HasManHourOverrun,
                PlannedDeliveryDate = AtlasMetrics.SavedPlannedDelivery(t), t.ActualDeliveryDate, t.DeadlineComparisonDate,
                t.UsesTodayForDeadline, t.Phases }),
            Note = "Deadline overdue and man-hour overrun are different assessments. Actual dates are never filled from the comparison date." });
    }

    internal async Task<string> GetProjectMembersAsync(int projectId, int skip, int take)
    {
        await ProjectAccessAsync(projectId, "projects.view");
        var canReadTasks = await authorization.CanAsync(projectId, "tasks.view");
        await using var db = await factory.CreateDbContextAsync();
        var query = db.MemberAssignedProjects.AsNoTracking().Where(m => m.ProjectId == projectId &&
            m.IsCurrent && m.StartDate <= Today && m.EndDate == null);
        var ids = await query.Select(m => m.StaffId).Distinct().Order().ToListAsync();
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var selected = ids.Skip(skip).Take(take).ToArray();
        var names = await users.GetStaffNamesByIdsAsync(selected);
        var assignments = canReadTasks ? await db.TaskDetails.AsNoTracking()
            .Where(d => d.ProjectPhase.ProjectId == projectId && d.StaffId.HasValue && selected.Contains(d.StaffId.Value))
            .Select(d => new { StaffId = d.StaffId!.Value, d.TaskId, d.TaskStatus }).ToListAsync() : null;
        return Json(new { ProjectId = projectId, AsOfDate = Today, SourceUrl = Source(projectId), TotalCount = ids.Count,
            Offset = skip, NextOffset = skip + selected.Length < ids.Count ? (int?)(skip + selected.Length) : null,
            TaskAssignmentsVisible = canReadTasks,
            Members = selected.Select(id => new { StaffId = id, Name = names.GetValueOrDefault(id, "Unknown staff"),
                AssignedTasks = assignments is null ? (int?)null : assignments.Where(d => d.StaffId == id).Select(d => d.TaskId).Distinct().Count(),
                OpenTasks = assignments is null ? (int?)null : assignments.Where(d => d.StaffId == id && d.TaskStatus is 0 or 1 or 3).Select(d => d.TaskId).Distinct().Count() }) });
    }

    internal async Task<string> GetTeamWorkloadAsync(int teamId, string start, string end, int skip, int take)
    {
        var actor = await Actor();
        if (teamId == 0) teamId = await currentUser.GetTeamIdAsync() ?? throw new ArgumentException("Select a team.");
        if (!await permissions.IsAdministratorAsync(actor) && teamId != await currentUser.GetTeamIdAsync())
            throw new UnauthorizedAccessException("Team workload is limited to your own team.");
        var from = Day(start); var to = Day(end); ValidateRange(from, to);
        var taskIds = await permissions.GetAccessibleProjectIdsAsync(actor, "tasks.view", teamId);
        var progressIds = await permissions.GetAccessibleProjectIdsAsync(actor, "tasks.progress.view", teamId);
        var allowed = taskIds.Intersect(progressIds).ToArray();
        if (allowed.Length == 0) throw new UnauthorizedAccessException("Task and progress permissions are required for workload data.");
        await using var db = await factory.CreateDbContextAsync();
        var memberIds = await db.TeamMembers.AsNoTracking().Where(m => m.TeamId == teamId && m.IsCurrent)
            .Select(m => m.StaffId).Distinct().Order().ToListAsync();
        var endExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var data = await db.TaskDetails.AsNoTracking().Where(d => allowed.Contains(d.ProjectPhase.ProjectId) &&
            d.PlanStartDate < endExclusive && d.PlanEndDate >= from.ToDateTime(TimeOnly.MinValue))
            .Select(d => new TaskDetail { StaffId = d.StaffId, TaskId = d.TaskId, TaskStatus = d.TaskStatus,
                ManHours = d.ManHours, ActualManHours = d.ActualManHours }).ToListAsync();
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var page = memberIds.Skip(skip).Take(take).ToArray();
        var names = await users.GetStaffNamesByIdsAsync(page);
        return Json(new { TeamId = teamId, Start = from, End = to, AsOfDate = Today,
            AuthorizedProjectCount = allowed.Length, TotalCount = memberIds.Count, Offset = skip,
            NextOffset = skip + page.Length < memberIds.Count ? (int?)(skip + page.Length) : null,
            Members = page.Select(id => new { StaffId = id, Name = names.GetValueOrDefault(id, "Unknown staff"),
                AssignedTasks = data.Where(d => d.StaffId == id).Select(d => d.TaskId).Distinct().Count(),
                OpenTasks = data.Where(d => d.StaffId == id && d.TaskStatus is 0 or 1 or 3).Select(d => d.TaskId).Distinct().Count(),
                Hours = AtlasMetrics.Hours(data.Where(d => d.StaffId == id)) }),
            Note = "Only authorized projects and saved phases whose planned dates overlap the range. Hours are full phase totals, not prorated or timesheet hours. No leave/capacity data is available; do not label a member overloaded or grade productivity." });
    }

    internal async Task<string> GetExternalReviewsAsync(int projectId, string start, string end, string search, int skip, int take)
    {
        await ProjectAccessAsync(projectId, ExternalReviewRules.View);
        var from = Day(start); var to = Day(end); ValidateRange(from, to);
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var page = await reviews.GetPageAsync(new(new(projectId, from, to, Search: search ?? ""), false, skip, take));
        return Json(new { ProjectId = projectId, Start = from, End = to, AsOfDate = Today,
            TotalCount = page.Count, Offset = skip, ReturnedCount = page.Rows.Count,
            NextOffset = skip + page.Rows.Count < page.Count ? (int?)(skip + page.Rows.Count) : null,
            SourceUrl = "/external-review", Rows = page.Rows.Select(r => new { r.Id, r.ReviewNo, r.ReviewDate,
                r.TaskName, r.ChildPhaseName, r.ReviewPhaseName, r.CategoryEn, r.CategoryJa,
                r.MemberName, r.ReviewPoint, r.Remark }) });
    }

    internal async Task<string> GetReviewSummaryAsync(int projectId, string start, string end, string interval)
    {
        await ProjectAccessAsync(projectId, ExternalReviewRules.View);
        var from = Day(start); var to = Day(end); ValidateRange(from, to);
        if (!Enum.TryParse<ExternalReviewInterval>(interval, true, out var unit) || !Enum.IsDefined(unit))
            throw new ArgumentException("Review interval must be Weekly or Monthly.");
        var result = await reviews.GetSummaryAsync(new(projectId, from, to), unit);
        var categoryTotals = result.Categories.Select(c => new { c.Id, Name = c.SecondaryName ?? c.PrimaryName,
            Count = result.Periods.Sum(p => p.CategoryCounts.GetValueOrDefault(c.Id)) })
            .OrderByDescending(c => c.Count).ThenBy(c => c.Id).ToArray();
        return Json(new { ProjectId = projectId, Start = from, End = to, AsOfDate = Today,
            result.Total, result.TaskCount, result.MemberCount, Interval = result.Interval.ToString(), result.Periods,
            CategoryTotals = categoryTotals,
            Categories = result.Categories.Select(c => new { c.Id, c.SecondaryName, c.PrimaryName, c.ReviewPhaseId }),
            Phases = result.Phases.Select(p => new { p.Id, p.Name }), SourceUrl = "/external-review",
            Note = "Counts describe recorded findings. No resolved/unresolved status or defect severity is stored here." });
    }

    internal async Task<string> GetProjectCalendarAsync(int projectId, string start, string end, decimal? manHours)
    {
        await ProjectAccessAsync(projectId, "tasks.view");
        var from = Day(start); var to = Day(end); ValidateRange(from, to);
        if (to.DayNumber - from.DayNumber > 366) throw new ArgumentException("Calendar queries support up to one year.");
        if (manHours is < 0 or > 100000) throw new ArgumentException("Enter hours between 0 and 100,000.");
        var fromDate = from.ToDateTime(TimeOnly.MinValue); var toDate = to.ToDateTime(TimeOnly.MinValue);
        var daily = await settings.GetWorkingHoursPerDayAsync(projectId);
        var days = await calendar.GetWorkingDaysAsync(fromDate, toDate);
        var exceptions = await calendar.GetCalendarExceptionsAsync(fromDate, toDate);
        var hours = await calendar.CalculateManHoursAsync(fromDate, toDate, projectId);
        var calculatedEnd = manHours is > 0 ? (DateTime?)await calendar.CalculateEndDateAsync(fromDate, manHours.Value, projectId) : null;
        return Json(new { ProjectId = projectId, Start = from, End = to, WorkingHoursPerDay = daily,
            WorkingDays = days.Count, CalculatedManHours = hours, RequestedManHours = manHours,
            CalculatedEndDate = calculatedEnd?.ToString("yyyy-MM-dd"), Exceptions = exceptions,
            AsOfDate = Today, SourceUrl = await TaskSource(projectId), Note = "Calculation only. No project setting or task schedule was changed." });
    }

    internal async Task<string> CompareProjectsAsync(int firstProjectId, int secondProjectId)
    {
        // Complete both access checks before collecting either project's facts.
        await ProgressAccess(firstProjectId); await ProgressAccess(secondProjectId);
        using var first = JsonDocument.Parse(await GetProjectProgressAsync(firstProjectId));
        using var second = JsonDocument.Parse(await GetProjectProgressAsync(secondProjectId));
        return Json(new { AsOfDate = Today, First = first.RootElement, Second = second.RootElement,
            Note = "Compare completion, recorded effort and deadline assessments. Project size and missing data differ; do not infer staff quality or productivity." });
    }

    internal async Task<string> GetHistoryAsync(int projectId, string category, string action,
        string? start, string? end, int? actorId, int skip, int take)
    {
        await ProjectAccessAsync(projectId, "projects.view");
        if (category.Equals("archive", StringComparison.OrdinalIgnoreCase)) category = "Lifecycle";
        if (!Enum.TryParse<AuditHistoryCategory>(category, true, out var section) || !Enum.IsDefined(section))
            throw new ArgumentException("History category must be All, Timeline, Status, Name, Members, Phases, or Lifecycle.");
        if (!Enum.TryParse<AuditHistoryAction>(action, true, out var operation) || !Enum.IsDefined(operation))
            throw new ArgumentException("History action must be All, Create, Update, or Delete.");
        var from = AtlasTaskQuery.Day(start); var to = AtlasTaskQuery.Day(end);
        if (from > to) throw new ArgumentException("The history date range is reversed.");
        await using var db = await factory.CreateDbContextAsync();
        IQueryable<AuditLog> query = db.AuditLogs;
        var fields = AuditHistoryFilters.GetFields(section);
        if (fields.Length > 0)
        {
            var fieldJson = JsonSerializer.Serialize(fields);
            query = db.AuditLogs.FromSqlInterpolated($"""
                SELECT [audit].* FROM [AuditLogs] AS [audit]
                WHERE EXISTS (SELECT 1 FROM OPENJSON(CASE WHEN ISJSON([audit].[ChangesJson]) = 1
                  THEN [audit].[ChangesJson] ELSE N'[]' END) AS [change]
                  INNER JOIN OPENJSON({fieldJson}) AS [field]
                  ON [change].[key] = [field].[value] COLLATE Latin1_General_100_BIN2
                  WHERE [change].[type] = 5)
                """);
        }
        var entities = AuditHistoryFilters.GetEntities(section);
        query = query.AsNoTracking().Where(a => a.ProjectId == projectId && entities.Contains(a.EntityName));
        var actionName = AuditHistoryFilters.GetAction(operation);
        if (actionName is not null) query = query.Where(a => a.Action == actionName);
        if (actorId.HasValue) query = query.Where(a => a.ChangedByStaffId == actorId);
        // Match business calendar days while audit storage remains UTC.
        if (from.HasValue) { var utc = new DateTimeOffset(from.Value, TimeSpan.FromHours(6.5)).UtcDateTime; query = query.Where(a => a.ChangedAt >= utc); }
        if (to.HasValue) { var utc = new DateTimeOffset(to.Value.AddDays(1), TimeSpan.FromHours(6.5)).UtcDateTime; query = query.Where(a => a.ChangedAt < utc); }
        var count = await query.CountAsync(); skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var logs = await query.OrderByDescending(a => a.ChangedAt).ThenByDescending(a => a.Id).Skip(skip).Take(take).ToListAsync();
        var assignmentIds = logs.Where(a => a.EntityName == nameof(MemberAssignedProject) && a.EntityId.HasValue)
            .Select(a => a.EntityId!.Value).ToArray();
        var assignmentNames = await db.MemberAssignedProjects.AsNoTracking()
            .Where(m => m.ProjectId == projectId && assignmentIds.Contains(m.Id))
            .Select(m => new { m.Id, m.Staff.Name }).ToDictionaryAsync(m => m.Id, m => m.Name);
        var relatedIds = logs.ToDictionary(a => a.Id, RelatedStaffId);
        var names = await users.GetStaffNamesByIdsAsync(logs.Where(a => a.ChangedByStaffId.HasValue).Select(a => a.ChangedByStaffId!.Value)
            .Concat(relatedIds.Values.Where(id => id.HasValue).Select(id => id!.Value)));
        return Json(new { ProjectId = projectId, AsOfDate = Today, TotalCount = count, Offset = skip, ReturnedCount = logs.Count,
            NextOffset = skip + logs.Count < count ? (int?)(skip + logs.Count) : null, SourceUrl = Source(projectId),
            Events = logs.Select(a => new { Record = a.EntityName switch { "Tasks" => "Task", "TaskDetail" => "Task phase", "Project" => "Project", "MemberAssignedProject" => "Project assignment", "ProjectPhase" => "Project phase", _ => "Project record" }, a.Action,
                Actor = a.ChangedByStaffId.HasValue ? names.GetValueOrDefault(a.ChangedByStaffId.Value, "Unknown staff") : "Unknown user",
                RelatedMember = a.EntityName == nameof(MemberAssignedProject)
                    ? assignmentNames.GetValueOrDefault(a.EntityId ?? 0)
                        ?? (relatedIds[a.Id] is int memberId ? names.GetValueOrDefault(memberId) : null) : null,
                At = new DateTimeOffset(DateTime.SpecifyKind(a.ChangedAt, DateTimeKind.Utc)).ToOffset(TimeSpan.FromHours(6.5)),
                Changes = AtlasDisclosurePolicy.AuditChanges(a.ChangesJson), Reason = AtlasDisclosurePolicy.Display(a.Reason) }), Note = "Recorded changes are evidence of what changed, not proof of a delay's cause." });
    }

    private static int? RelatedStaffId(AuditLog log)
    {
        if (log.EntityName != nameof(MemberAssignedProject) || string.IsNullOrWhiteSpace(log.ChangesJson)) return null;
        try
        {
            using var json = JsonDocument.Parse(log.ChangesJson);
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("StaffId", out var change) || change.ValueKind != JsonValueKind.Object) return null;
            foreach (var side in new[] { "new", "old" })
                if (change.TryGetProperty(side, out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var value)) return value;
        }
        catch (JsonException) { }
        return null;
    }
}
