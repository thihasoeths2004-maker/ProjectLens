using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

public sealed class DashboardService(IDbContextFactory<ApplicationDbContext> factory,
    ICurrentUserService currentUser, IPermissionService permissions, TimeProvider clock) : IDashboardService
{
    private DateOnly Today => ExternalReviewRules.Today(clock.GetUtcNow());

    public async Task<DashboardAccess> GetAccessAsync(CancellationToken cancellationToken = default)
    {
        var actor = await currentUser.GetUserIdAsync();
        if (!await currentUser.IsAuthenticatedAsync() || actor is null or <= 0) throw Denied();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var admin = await permissions.IsAdministratorAsync(actor.Value, cancellationToken);
        var query = db.Projects.AsNoTracking().Where(p => p.IsActive);
        var projectIds = Array.Empty<int>();
        var taskIds = Array.Empty<int>();
        var progressIds = Array.Empty<int>();
        var reviewTeams = Array.Empty<int>();
        var managed = Array.Empty<int>();
        var today = Today;
        if (!admin)
        {
            projectIds = (await permissions.GetAccessibleProjectIdsAsync(actor.Value, "projects.view", cancellationToken: cancellationToken)).ToArray();
            taskIds = (await permissions.GetAccessibleProjectIdsAsync(actor.Value, "tasks.view", cancellationToken: cancellationToken)).ToArray();
            progressIds = (await permissions.GetAccessibleProjectIdsAsync(actor.Value, "tasks.progress.view", cancellationToken: cancellationToken)).ToArray();
            var membership = await db.TeamMembers.AsNoTracking().Where(m => m.StaffId == actor && m.IsCurrent)
                .Select(m => new { m.TeamId, Manager = m.Role.Name == ExternalReviewRules.ProjectManagerRole }).ToListAsync(cancellationToken);
            var reviews = new List<int>();
            foreach (var team in membership.Select(m => m.TeamId).Distinct())
            {
                if (await permissions.HasPermissionAsync(actor.Value, ExternalReviewRules.View, team, cancellationToken)) reviews.Add(team);
            }
            reviewTeams = reviews.ToArray();
            managed = membership.Where(m => m.Manager).Select(m => m.TeamId).ToArray();
            // Project/task grants are exact; review scope retains its existing assignment rules.
            // Filter before retrieving names or aggregates from inaccessible projects.
            query = query.Where(p => projectIds.Contains(p.Id) || taskIds.Contains(p.Id) ||
                (reviewTeams.Contains(p.TeamId) && (managed.Contains(p.TeamId) ||
                    p.Members.Any(m => m.StaffId == actor && m.StartDate <= today && (!m.EndDate.HasValue || m.EndDate >= today)))));
        }
        var rows = await query.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => new
        {
            p.Id, p.Name,
            Reviews = reviewTeams.Contains(p.TeamId) && (managed.Contains(p.TeamId) ||
                p.Members.Any(m => m.StaffId == actor && m.StartDate <= today && (!m.EndDate.HasValue || m.EndDate >= today)))
        }).ToListAsync(cancellationToken);
        return new(rows.Select(p => admin ? new DashboardProjectOption(p.Id, p.Name, true, true, true, true)
            : new(p.Id, p.Name, projectIds.Contains(p.Id), taskIds.Contains(p.Id),
                taskIds.Contains(p.Id) && progressIds.Contains(p.Id), p.Reviews)).ToArray());
    }

    private async Task<IReadOnlyList<DashboardProjectOption>> ScopeAsync(int projectId, CancellationToken ct)
    {
        if (projectId < 0) throw new ArgumentOutOfRangeException(nameof(projectId));
        var access = await GetAccessAsync(ct);
        if (projectId == 0) return access.Projects;
        var project = access.Projects.FirstOrDefault(p => p.Id == projectId) ?? throw Denied();
        return [project];
    }

    private sealed record Assessed(WBSProgressTaskFacts Facts, WBSProgressTaskAssessment Assessment)
    {
        public bool Completed => Assessment.Status == WBSDefaults.TASK_STATUS_COMPLETED;
        public bool Open => Assessment.Status is WBSDefaults.TASK_STATUS_NOT_STARTED or WBSDefaults.TASK_STATUS_IN_PROGRESS or WBSDefaults.TASK_STATUS_ON_HOLD;
        public bool Overdue => Open && Assessment.IsDeadlineOverdue == true;
        public bool Upcoming(DateTime today) => Open && Facts.PlannedCount == Facts.DeliveryCount && Facts.DeliveryCount > 0 &&
            Facts.PlannedEnd >= today && Facts.PlannedEnd < today.AddDays(3);
    }

    private static async Task<Assessed[]> FactsAsync(ApplicationDbContext db, int[] ids, DateTime today, CancellationToken ct)
    {
        var minimum = DateTime.MinValue;
        // One compact SQL aggregate per task, not full WBS rows, photos or custom values.
        var facts = await db.TaskDetails.AsNoTracking().Where(d => ids.Contains(d.ProjectPhase.ProjectId))
            .GroupBy(d => new { d.ProjectPhase.ProjectId, d.TaskId }).Select(g => new WBSProgressTaskFacts
            {
                ProjectId = g.Key.ProjectId, TaskId = g.Key.TaskId, Count = g.Count(),
                Unknown = g.Count(d => d.TaskStatus > WBSDefaults.TASK_STATUS_CANCELLED),
                Completed = g.Count(d => d.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED),
                Cancelled = g.Count(d => d.TaskStatus == WBSDefaults.TASK_STATUS_CANCELLED),
                Running = g.Count(d => d.TaskStatus == WBSDefaults.TASK_STATUS_IN_PROGRESS),
                OnHold = g.Count(d => d.TaskStatus == WBSDefaults.TASK_STATUS_ON_HOLD),
                DeliveryCount = g.Count(d => d.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED),
                PlannedCount = g.Count(d => d.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED && d.PlanEndDate.Date != minimum),
                DeliveredCount = g.Count(d => d.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED),
                DeliveredWithDates = g.Count(d => d.TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED && d.PlanEndDate.Date != minimum && d.ActualEndDate.HasValue && d.ActualEndDate.Value.Date != minimum),
                OpenRunning = g.Count(d => d.TaskStatus == WBSDefaults.TASK_STATUS_IN_PROGRESS && (!d.ActualEndDate.HasValue || d.ActualEndDate.Value.Date == minimum)),
                PlannedEnd = g.Where(d => d.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED && d.PlanEndDate.Date != minimum).Max(d => (DateTime?)d.PlanEndDate.Date),
                ActualEnd = g.Where(d => d.TaskStatus != WBSDefaults.TASK_STATUS_CANCELLED && d.ActualEndDate.HasValue && d.ActualEndDate.Value.Date != minimum).Max(d => (DateTime?)d.ActualEndDate!.Value.Date),
                HasHourOverrun = g.Any(d => d.ManHours >= 0 && d.ActualManHours >= 0 && d.ActualManHours > d.ManHours),
                OverrunHours = g.Sum(d => d.ManHours >= 0 && d.ActualManHours >= 0 && d.ActualManHours > d.ManHours ? d.ActualManHours!.Value - d.ManHours!.Value : 0m)
            }).ToListAsync(ct);
        return facts.Select(f => new Assessed(f, WBSProgressTaskRules.Assess(f, today))).ToArray();
    }

    public async Task<DashboardDelivery> GetDeliveryAsync(DashboardRequest request, CancellationToken cancellationToken = default)
    {
        if (request.ProjectPage < 0) throw new ArgumentOutOfRangeException(nameof(request));
        var scope = await ScopeAsync(request.ProjectId, cancellationToken);
        var allowed = scope.Where(p => p.Progress).ToArray();
        if (allowed.Length == 0) throw Denied();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var today = Today.ToDateTime(TimeOnly.MinValue);
        var facts = await FactsAsync(db, allowed.Select(p => p.Id).ToArray(), today, cancellationToken);
        var projects = allowed.Skip(checked(request.ProjectPage * 6)).Take(6).Select(p =>
        {
            var ts = facts.Where(t => t.Facts.ProjectId == p.Id).ToArray();
            var completed = ts.Count(t => t.Completed);
            return new DashboardProjectSummary(p.Id, p.Name, ts.Length, completed, ts.Count(t => t.Overdue),
                ts.Count(t => t.Open && t.Assessment.IsDeadlineOverdue == null),
                ts.Length == 0 ? 0 : decimal.Round(100m * completed / ts.Length, 1),
                ts.Where(t => t.Open && t.Facts.PlannedCount == t.Facts.DeliveryCount && t.Facts.PlannedEnd >= today)
                    .Select(t => t.Facts.PlannedEnd).DefaultIfEmpty().Min(), p.Projects);
        }).ToArray();
        var attention = facts.Where(t => request.Upcoming ? t.Upcoming(today) : t.Overdue)
            .OrderBy(t => t.Facts.PlannedEnd).ThenBy(t => t.Facts.ProjectId).ThenBy(t => t.Facts.TaskId).ToArray();
        var rows = await ReadTaskRowsAsync(db, attention.Take(3).ToArray(), scope, cancellationToken);
        return new(Today, clock.GetUtcNow(), scope.Count, allowed.Length, facts.Length, facts.Count(t => t.Completed),
            facts.Count(t => t.Overdue), facts.Count(t => t.Upcoming(today)), facts.Count(t => t.Facts.HasHourOverrun),
            facts.Sum(t => t.Facts.OverrunHours), facts.Count(t => t.Open && t.Assessment.IsDeadlineOverdue == null),
            allowed.Length, projects, attention.Length, rows);
    }

    public async Task<DashboardTaskPage> GetTasksAsync(int projectId, DashboardTaskFilter filter, int page, CancellationToken cancellationToken = default)
    {
        if (page < 0 || !Enum.IsDefined(filter)) throw new ArgumentOutOfRangeException(nameof(page));
        var scope = await ScopeAsync(projectId, cancellationToken);
        var ids = scope.Where(p => p.Progress).Select(p => p.Id).ToArray();
        if (ids.Length == 0) throw Denied();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var today = Today.ToDateTime(TimeOnly.MinValue);
        var facts = await FactsAsync(db, ids, today, cancellationToken);
        var selected = facts.Where(t => filter switch
        {
            DashboardTaskFilter.Completed => t.Completed,
            DashboardTaskFilter.EffortOverrun => t.Facts.HasHourOverrun,
            DashboardTaskFilter.Upcoming => t.Upcoming(today),
            _ => t.Overdue
        }).OrderBy(t => t.Facts.PlannedEnd).ThenBy(t => t.Facts.ProjectId).ThenBy(t => t.Facts.TaskId).ToArray();
        return new(selected.Length, await ReadTaskRowsAsync(db, selected.Skip(checked(page * 20)).Take(20).ToArray(), scope, cancellationToken));
    }

    private static async Task<IReadOnlyList<DashboardTaskSummary>> ReadTaskRowsAsync(ApplicationDbContext db, Assessed[] selected,
        IReadOnlyList<DashboardProjectOption> scope, CancellationToken ct)
    {
        if (selected.Length == 0) return [];
        var taskIds = selected.Select(t => t.Facts.TaskId).Distinct().ToArray();
        var projectIds = selected.Select(t => t.Facts.ProjectId).Distinct().ToArray();
        var names = await db.TaskDetails.AsNoTracking().Where(d => projectIds.Contains(d.ProjectPhase.ProjectId) && taskIds.Contains(d.TaskId))
            .Select(d => new { d.TaskId, d.ProjectPhase.ProjectId, d.Task.Name, Assignee = d.Staff == null ? null : d.Staff.Name }).ToListAsync(ct);
        return selected.Select(t =>
        {
            var rows = names.Where(n => n.ProjectId == t.Facts.ProjectId && n.TaskId == t.Facts.TaskId).ToArray();
            return new DashboardTaskSummary(t.Facts.ProjectId, t.Facts.TaskId, scope.First(p => p.Id == t.Facts.ProjectId).Name,
                rows.FirstOrDefault()?.Name ?? "Task unavailable", string.Join(", ", rows.Select(n => n.Assignee).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct()),
                t.Facts.PlannedCount == t.Facts.DeliveryCount ? t.Facts.PlannedEnd : null, t.Facts.OverrunHours,
                WBSProgressTaskQuery.Label(WBSProgressTaskQuery.StatusCategory(t.Assessment.Status)));
        }).ToArray();
    }

    public async Task<DashboardReviews> GetReviewsAsync(int projectId, DateOnly month, CancellationToken cancellationToken = default)
    {
        var today = Today;
        var start = new DateOnly(month.Year, month.Month, 1);
        if (start > today || start < new DateOnly(today.Year, today.Month, 1).AddMonths(-11))
            throw new ArgumentOutOfRangeException(nameof(month), "Choose one of the last 12 months.");
        var end = start.AddMonths(1).AddDays(-1);
        if (end > today) end = today;
        var scope = await ScopeAsync(projectId, cancellationToken);
        var ids = scope.Where(p => p.Reviews).Select(p => p.Id).ToArray();
        if (ids.Length == 0) throw Denied();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var query = db.ExternalReviews.AsNoTracking().Where(r => ids.Contains(r.ProjectId) && r.ReviewDate >= start && r.ReviewDate <= end);
        var daily = await query.GroupBy(r => r.ReviewDate).Select(g => new { Date = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var tasks = await query.Select(r => new { r.ProjectId, r.TaskDetail.TaskId }).Distinct().CountAsync(cancellationToken);
        var categories = await query.GroupBy(r => new { r.ReviewPhaseCategoryId, r.ReviewPhaseCategory.NameEn, r.ReviewPhaseCategory.NameJa })
            .Select(g => new { Id = g.Key.ReviewPhaseCategoryId, g.Key.NameEn, g.Key.NameJa, Count = g.Count() })
            .OrderByDescending(c => c.Count).ThenBy(c => c.Id).Take(4).ToListAsync(cancellationToken);
        var periods = new List<DashboardReviewPeriod>();
        for (var cursor = start; cursor <= end;)
        {
            var finish = ExternalReviewRules.Monday(cursor).AddDays(6);
            if (finish > end) finish = end;
            periods.Add(new(cursor, finish, daily.Where(d => d.Date >= cursor && d.Date <= finish).Sum(d => d.Count)));
            cursor = finish.AddDays(1);
        }
        return new(start, end, clock.GetUtcNow(), ids.Length, daily.Sum(d => d.Count), tasks,
            categories.Select(c => new DashboardCategory(c.Id, string.IsNullOrWhiteSpace(c.NameEn) ? c.NameJa : c.NameEn, c.NameJa, c.Count)).ToArray(), periods);
    }

    private static UnauthorizedAccessException Denied() => new("You do not have access to this dashboard information. Project and module permissions are required.");
}
