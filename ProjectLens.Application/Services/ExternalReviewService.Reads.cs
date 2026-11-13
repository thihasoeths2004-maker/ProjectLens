using ProjectLens.Shared.Services;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services;

public sealed partial class ExternalReviewService
{
    private sealed record GroupKey(DateOnly ReviewDate, int TaskDetailId, int MemberId);
    private static readonly Expression<Func<ExternalReview, ExternalReviewRow>> RowProjection = r => new(
        r.Id, r.ProjectId, r.Project.Name, r.TaskDetailId, r.TaskDetail.Task.Name, r.ProjectPhaseId, r.ProjectPhase.PhaseMaster.Name,
        r.ReviewPhaseId, r.PhaseMapping.ReviewPhase.Name, r.ReviewPhaseCategoryId, r.ReviewPhaseCategory.NameJa, r.ReviewPhaseCategory.NameEn,
        r.MemberId, r.Member.Name, r.ReviewNo, r.ReviewDate, r.ReviewPoint, r.Remark, r.RowVersion);

    // Page groups in SQL, then fetch only findings belonging to the visible groups.
    public async Task<ExternalReviewPage> GetPageAsync(ExternalReviewPageRequest request, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(db, request.Filter.ProjectId, ExternalReviewRules.View, cancellationToken);
        var scope = await ReviewScopeAsync(db, request.Filter.ProjectId, actor, cancellationToken, request.Filter.Lifecycle, request.Filter.Scope);
        var query = Filter(scope, request.Filter);
        var skip = Math.Max(0, request.Skip); var take = Math.Clamp(request.Take, 1, 100);
        if (!request.Grouped)
        {
            var findingCount = await query.CountAsync(cancellationToken);
            // Use supported fields before paging; dates and IDs resolve equal values consistently.
            var orderedFindings = (request.FindingSort, request.FindingSortDescending) switch
            {
                (ExternalReviewFindingSort.ReviewNo, false) => query.OrderBy(r => r.ReviewNo),
                (ExternalReviewFindingSort.ReviewNo, true) => query.OrderByDescending(r => r.ReviewNo),
                (ExternalReviewFindingSort.ReviewDate, false) => query.OrderBy(r => r.ReviewDate),
                (ExternalReviewFindingSort.TaskName, false) => query.OrderBy(r => r.TaskDetail.Task.Name),
                (ExternalReviewFindingSort.TaskName, true) => query.OrderByDescending(r => r.TaskDetail.Task.Name),
                (ExternalReviewFindingSort.ChildPhaseName, false) => query.OrderBy(r => r.ProjectPhase.PhaseMaster.Name),
                (ExternalReviewFindingSort.ChildPhaseName, true) => query.OrderByDescending(r => r.ProjectPhase.PhaseMaster.Name),
                (ExternalReviewFindingSort.CategoryJa, false) => query.OrderBy(r => r.ReviewPhaseCategory.NameJa),
                (ExternalReviewFindingSort.CategoryJa, true) => query.OrderByDescending(r => r.ReviewPhaseCategory.NameJa),
                (ExternalReviewFindingSort.ReviewPoint, false) => query.OrderBy(r => r.ReviewPoint),
                (ExternalReviewFindingSort.ReviewPoint, true) => query.OrderByDescending(r => r.ReviewPoint),
                (ExternalReviewFindingSort.Remark, false) => query.OrderBy(r => r.Remark),
                (ExternalReviewFindingSort.Remark, true) => query.OrderByDescending(r => r.Remark),
                _ => query.OrderByDescending(r => r.ReviewDate)
            };
            var findings = await orderedFindings.ThenByDescending(r => r.ReviewDate).ThenBy(r => r.Id)
                .Skip(skip).Take(take).Select(RowProjection).ToListAsync(cancellationToken);
            return await WithProjectPermissionsAsync(db, new(findingCount, findings, [])
            {
                HasProjectReviews = findingCount > 0 || await scope.AnyAsync(cancellationToken)
            }, actor, cancellationToken);
        }
        var groups = query.GroupBy(r => new { r.ReviewDate, r.TaskDetailId, r.MemberId });
        var count = await groups.CountAsync(cancellationToken);
        // Apply the grid's supported sort in SQL before paging; ties retain a stable group order.
        var ordered = (request.GroupSort, request.GroupSortDescending) switch
        {
            (ExternalReviewGroupSort.ReviewDate, false) => groups.OrderBy(g => g.Key.ReviewDate),
            (ExternalReviewGroupSort.ProjectName, false) => groups.OrderBy(g => g.Min(r => r.Project.Name)),
            (ExternalReviewGroupSort.ProjectName, true) => groups.OrderByDescending(g => g.Min(r => r.Project.Name)),
            (ExternalReviewGroupSort.TaskName, false) => groups.OrderBy(g => g.Min(r => r.TaskDetail.Task.Name)),
            (ExternalReviewGroupSort.TaskName, true) => groups.OrderByDescending(g => g.Min(r => r.TaskDetail.Task.Name)),
            (ExternalReviewGroupSort.ChildPhaseName, false) => groups.OrderBy(g => g.Min(r => r.ProjectPhase.PhaseMaster.Name)),
            (ExternalReviewGroupSort.ChildPhaseName, true) => groups.OrderByDescending(g => g.Min(r => r.ProjectPhase.PhaseMaster.Name)),
            (ExternalReviewGroupSort.Total, false) => groups.OrderBy(g => g.Count()),
            (ExternalReviewGroupSort.Total, true) => groups.OrderByDescending(g => g.Count()),
            _ => groups.OrderByDescending(g => g.Key.ReviewDate)
        };
        var keys = await ordered.ThenByDescending(g => g.Key.ReviewDate).ThenBy(g => g.Key.TaskDetailId).ThenBy(g => g.Key.MemberId)
            .Skip(skip).Take(take).Select(g => new GroupKey(g.Key.ReviewDate, g.Key.TaskDetailId, g.Key.MemberId)).ToListAsync(cancellationToken);
        if (keys.Count == 0) return new(count, [], [])
        {
            HasProjectReviews = count > 0 || await scope.AnyAsync(cancellationToken)
        };
        var rows = await query.Where(GroupPredicate(keys)).Select(RowProjection).ToListAsync(cancellationToken);
        var byGroup = rows.GroupBy(r => new GroupKey(r.ReviewDate, r.TaskDetailId, r.MemberId)).ToDictionary(g => g.Key, g => g.ToList());
        var page = new List<ExternalReviewGroup>();
        foreach (var key in keys)
        {
            if (!byGroup.TryGetValue(key, out var findings)) continue;
            var first = findings[0];
            page.Add(new(first.ReviewDate, first.ProjectId, first.ProjectName, first.TaskDetailId, first.TaskName,
                first.ChildPhaseName, first.ReviewPhaseName, first.MemberName, findings.OrderBy(r => r.Id).ToList()));
        }
        return await WithProjectPermissionsAsync(db, new(count, [], page), actor, cancellationToken);
    }

    // Scope every aggregate, page and existence check before applying user filters or paging.
    private async Task<IQueryable<ExternalReview>> ReviewScopeAsync(ApplicationDbContext db, int projectId, int actor, CancellationToken ct, ProjectLifecycleView? lifecycle = null, ExternalReviewScope? reviewScope = null)
    {
        var query = db.ExternalReviews.AsNoTracking();
        var projects = await ViewableProjectsAsync(db, actor, await permissions.IsAdministratorAsync(actor, ct), ct);
        projects = ApplyScope(projects, lifecycle, reviewScope);
        if (projectId != 0)
        {
            projects = projects.Where(p => p.Id == projectId);
            if (!await projects.AnyAsync(ct)) throw Denied();
        }
        return query.Where(r => projects.Select(p => p.Id).Contains(r.ProjectId));
    }

    // Keep every permitted finding visible; derive actions from its current task assignment.
    // Batch lookups for the visible page rather than querying ownership once per row.
    private async Task<ExternalReviewPage> WithProjectPermissionsAsync(ApplicationDbContext db, ExternalReviewPage page, int actor, CancellationToken ct)
    {
        var findings = page.Rows.Concat(page.Groups.SelectMany(g => g.Findings)).ToArray();
        var ids = findings.Select(r => r.ProjectId).Distinct().ToArray();
        var projects = await db.Projects.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new ExternalReviewProject(p.Id, p.Name, p.TeamId)).ToListAsync(ct);
        var admin = await permissions.IsAdministratorAsync(actor, ct);
        var grants = await ProjectPermissionsAsync(db, actor, admin, projects, ct);
        HashSet<int> managedTeams = admin ? [] : (await ManagedTeams(db, actor).ToListAsync(ct)).ToHashSet();
        var taskIds = findings.Select(r => r.TaskDetailId).Distinct().ToArray();
        HashSet<int> ownedTasks = admin ? [] : (await db.TaskDetails.AsNoTracking().Where(t => taskIds.Contains(t.Id) && t.StaffId == actor)
            .Select(t => t.Id).ToListAsync(ct)).ToHashSet();
        var teams = projects.ToDictionary(p => p.Id, p => p.TeamId);
        var updated = findings.ToDictionary(r => r.Id, r => r with
        {
            Actions = FindingActions(grants[r.ProjectId], admin || managedTeams.Contains(teams[r.ProjectId]) || ownedTasks.Contains(r.TaskDetailId))
        });
        return page with
        {
            ProjectPermissions = grants,
            Rows = page.Rows.Select(r => updated[r.Id]).ToArray(),
            Groups = page.Groups.Select(g => g with { Findings = g.Findings.Select(r => updated[r.Id]).ToArray() }).ToArray()
        };
    }

    // Aggregate daily counts on the server; both intervals use this same filtered source.
    public async Task<ExternalReviewSummary> GetSummaryAsync(ExternalReviewFilter filter, ExternalReviewInterval interval,
        CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(db, filter.ProjectId, ExternalReviewRules.View, cancellationToken);
        var query = Filter(await ReviewScopeAsync(db, filter.ProjectId, actor, cancellationToken, filter.Lifecycle, filter.Scope), filter with { Drill = null });
        var facts = await query.GroupBy(r => new { r.ReviewDate, r.ReviewPhaseId, r.ReviewPhaseCategoryId })
            .Select(g => new ExternalReviewDailyCount(g.Key.ReviewDate, g.Key.ReviewPhaseId, g.Key.ReviewPhaseCategoryId, g.Count()))
            .ToListAsync(cancellationToken);
        var taskCount = await query.Select(r => new { r.ProjectId, r.TaskDetail.TaskId }).Distinct().CountAsync(cancellationToken);
        var memberCount = await query.Select(r => r.MemberId).Distinct().CountAsync(cancellationToken);
        var motherIds = facts.Select(x => x.ReviewPhaseId).Distinct().ToArray();
        var categoryIds = facts.Select(x => x.CategoryId).Distinct().ToArray();
        var phases = await PhaseOptions(db, p => (!filter.ReviewPhaseId.HasValue || p.Id == filter.ReviewPhaseId) &&
            (p.IsActive || motherIds.Contains(p.Id))).ToListAsync(cancellationToken);
        var categories = await CategoryOptions(db, c => (!filter.ReviewPhaseId.HasValue || c.ReviewPhaseId == filter.ReviewPhaseId) &&
            (c.IsActive || categoryIds.Contains(c.Id))).ToListAsync(cancellationToken);
        return new(facts.Sum(x => x.Count), taskCount, memberCount, interval,
            ExternalReviewRules.Periods(filter.Start, filter.End, interval, facts), phases, categories);
    }

    private static IQueryable<ExternalReview> Filter(IQueryable<ExternalReview> scope, ExternalReviewFilter filter)
    {
        ExternalReviewRules.ValidateRange(filter.Start, filter.End);
        var end = filter.End.AddDays(1);
        var query = scope.Where(r => r.ReviewDate >= filter.Start && r.ReviewDate < end);
        if (filter.ReviewPhaseId.HasValue) query = query.Where(r => r.ReviewPhaseId == filter.ReviewPhaseId);
        if (filter.ProjectPhaseId.HasValue) query = query.Where(r => r.ProjectPhaseId == filter.ProjectPhaseId);
        if (filter.Drill is { } drill)
            query = query.Where(r => r.ReviewDate >= drill.Start && r.ReviewDate <= drill.End &&
                (!drill.ReviewPhaseId.HasValue || r.ReviewPhaseId == drill.ReviewPhaseId) &&
                (!drill.CategoryId.HasValue || r.ReviewPhaseCategoryId == drill.CategoryId));
        var term = (filter.Search ?? "").Trim().ToUpperInvariant();
        if (term.Length > 200) throw new InvalidOperationException("Use up to 200 characters for search.");
        if (term.Length > 0) query = query.Where(r => r.ReviewNo.ToUpper().Contains(term) || r.TaskDetail.Task.Name.ToUpper().Contains(term) ||
            r.Member.Name.ToUpper().Contains(term) || r.Project.Name.ToUpper().Contains(term) || r.ReviewPhaseCategory.NameJa.ToUpper().Contains(term) ||
            (r.ReviewPhaseCategory.NameEn != null && r.ReviewPhaseCategory.NameEn.ToUpper().Contains(term)) ||
            (r.ReviewPoint != null && r.ReviewPoint.ToUpper().Contains(term)) || (r.Remark != null && r.Remark.ToUpper().Contains(term)));
        return query;
    }

    // Shared parameter expressions avoid loading cross-products of unrelated date/task/member groups.
    private static Expression<Func<ExternalReview, bool>> GroupPredicate(IEnumerable<GroupKey> keys)
    {
        var parameter = Expression.Parameter(typeof(ExternalReview), "review");
        Expression body = Expression.Constant(false);
        foreach (var key in keys)
        {
            var date = Expression.Equal(Expression.Property(parameter, nameof(ExternalReview.ReviewDate)), Expression.Constant(key.ReviewDate));
            var task = Expression.Equal(Expression.Property(parameter, nameof(ExternalReview.TaskDetailId)), Expression.Constant(key.TaskDetailId));
            var member = Expression.Equal(Expression.Property(parameter, nameof(ExternalReview.MemberId)), Expression.Constant(key.MemberId));
            body = Expression.OrElse(body, Expression.AndAlso(date, Expression.AndAlso(task, member)));
        }
        return Expression.Lambda<Func<ExternalReview, bool>>(body, parameter);
    }
}
