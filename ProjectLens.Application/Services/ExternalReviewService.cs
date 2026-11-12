using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services;

// Keep authorization and data access in the same service boundary as the existing permission service.
public sealed partial class ExternalReviewService(IDbContextFactory<ApplicationDbContext> factory,
    ICurrentUserService currentUser, IPermissionService permissions, TimeProvider clock) : IExternalReviewService
{
    private DateOnly Today => ExternalReviewRules.Today(clock.GetUtcNow());

    public async Task<ExternalReviewAccess> GetAccessAsync(CancellationToken cancellationToken = default, ProjectLifecycleView? lifecycle = null, ExternalReviewScope? reviewScope = null)
    {
        var actor = await ActorAsync();
        var admin = await permissions.IsAdministratorAsync(actor, cancellationToken);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var query = await ViewableProjectsAsync(db, actor, admin, cancellationToken);
        query = ApplyScope(query, lifecycle, reviewScope);
        var projects = await query.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => new ExternalReviewProject(p.Id, p.Name, p.TeamId)).ToListAsync(cancellationToken);
        return new(admin, projects);
    }

    public async Task<ExternalReviewPermissions> GetPermissionsAsync(int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        try
        {
            var actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.View, cancellationToken);
            var admin = await permissions.IsAdministratorAsync(actor, cancellationToken);
            if (projectId == 0 && admin) return new(true, false, true, true, true, true);
            var query = await ViewableProjectsAsync(db, actor, admin, cancellationToken);
            if (projectId != 0) query = query.Where(p => p.Id == projectId);
            var projects = await query.Select(p => new ExternalReviewProject(p.Id, p.Name, p.TeamId)).ToListAsync(cancellationToken);
            var grants = await ProjectPermissionsAsync(db, actor, admin, projects, cancellationToken);
            return projectId != 0 ? grants.GetValueOrDefault(projectId, ExternalReviewPermissions.None) : new(true, false,
                grants.Values.Any(p => p.Edit), grants.Values.Any(p => p.Delete));
        }
        catch (UnauthorizedAccessException) { return ExternalReviewPermissions.None; }
    }

    public async Task<ExternalReviewLookups> GetLookupsAsync(int projectId, CancellationToken cancellationToken = default, ProjectLifecycleView? lifecycle = null, ExternalReviewScope? reviewScope = null)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(db, projectId, ExternalReviewRules.View, cancellationToken);
        if (projectId != 0 && !await ApplyScope(db.Projects, lifecycle, reviewScope).AnyAsync(p => p.Id == projectId, cancellationToken)) throw Denied();
        var phases = await PhaseOptions(db).ToListAsync(cancellationToken);
        var categories = await CategoryOptions(db).ToListAsync(cancellationToken);
        var scope = projectId == 0 ? await ViewableProjectsAsync(db, actor,
            await permissions.IsAdministratorAsync(actor, cancellationToken), cancellationToken) : null;
        if (scope != null) scope = ApplyScope(scope, lifecycle, reviewScope);
        var children = await ReadChildrenAsync(db, projectId, cancellationToken, scope);
        if (projectId == 0) return new(phases, categories, children, [], []);
        var tasks = await db.TaskDetails.AsNoTracking().Where(t => t.ProjectPhase.ProjectId == projectId)
            .OrderBy(t => t.Task.Name).Select(t => new ExternalReviewTaskOption(t.Id, t.Task.Name, t.ProjectPhaseId, t.StaffId)).ToListAsync(cancellationToken);
        var members = await db.Staffs.AsNoTracking().Where(s => s.MemberAssignedProjects.Any(m => m.ProjectId == projectId) ||
                db.TaskDetails.Any(t => t.ProjectPhase.ProjectId == projectId && t.StaffId == s.Id) ||
                db.ExternalReviews.Any(r => r.ProjectId == projectId && r.MemberId == s.Id))
            .OrderBy(s => s.Name).Select(s => new ExternalReviewMemberOption(s.Id, s.Name)).ToListAsync(cancellationToken);
        return new(phases, categories, children, tasks, members);
    }

    // Setup locks consider every finding, independently of register date and search filters.
    private static async Task<IReadOnlyList<ExternalReviewChildOption>> ReadChildrenAsync(ApplicationDbContext db, int projectId, CancellationToken cancellationToken,
        IQueryable<Project>? scope = null)
    {
        var query = db.ProjectPhases.AsNoTracking().Where(p => projectId == 0 || p.ProjectId == projectId);
        if (scope != null) query = query.Where(p => scope.Select(project => project.Id).Contains(p.ProjectId));
        var childData = await query
            .OrderBy(p => p.PhaseMaster.Name).Select(p => new
            {
                p.Id,
                PhaseName = p.PhaseMaster.Name,
                ProjectName = projectId == 0 ? p.Project.Name : null,
                ReviewPhaseId = db.ExternalReviewPhaseMappings.Where(m => m.ProjectPhaseId == p.Id).Select(m => (int?)m.ReviewPhaseId).FirstOrDefault(),
                RowVersion = db.ExternalReviewPhaseMappings.Where(m => m.ProjectPhaseId == p.Id).Select(m => m.RowVersion).FirstOrDefault(),
                FindingCount = db.ExternalReviews.Count(r => r.ProjectPhaseId == p.Id)
            })
            .ToListAsync(cancellationToken);
        // Coalesce after SQL materialization: a SQL rowversion fallback pads an empty array to eight zero bytes.
        return childData.Select(p => new ExternalReviewChildOption(p.Id,
            projectId == 0 ? $"{p.ProjectName} · {p.PhaseName}" : p.PhaseName,
            p.ReviewPhaseId, p.RowVersion ?? [], p.FindingCount)).ToList();
    }

    // Every read surface shares the exact project grant scope, including permitted inactive history.
    private async Task<IQueryable<Project>> ViewableProjectsAsync(ApplicationDbContext db, int actor, bool admin, CancellationToken ct)
    {
        var query = db.Projects.AsNoTracking();
        if (admin) return query;
        var allowed = await permissions.GetAccessibleProjectIdsAsync(actor, ExternalReviewRules.View, cancellationToken: ct);
        return query.Where(p => allowed.Contains(p.Id));
    }

    private async Task<IReadOnlyDictionary<int, ExternalReviewPermissions>> ProjectPermissionsAsync(ApplicationDbContext db, int actor, bool admin,
        IReadOnlyList<ExternalReviewProject> projects, CancellationToken ct)
    {
        var ids = projects.Select(p => p.Id).ToArray();
        var writable = await ApplyScope(db.Projects.Where(p => ids.Contains(p.Id)), null, ExternalReviewScope.Working).Select(p => p.Id).ToListAsync(ct);
        const string locked = "Project status makes reviews and project phase mappings read-only.";
        if (admin) return projects.ToDictionary(p => p.Id, p => new ExternalReviewPermissions(true, writable.Contains(p.Id), writable.Contains(p.Id), writable.Contains(p.Id), true, true, writable.Contains(p.Id), writable.Contains(p.Id) ? null : locked));
        // Resolve each action once for the complete scope rather than querying each grid row.
        async Task<HashSet<int>> Allowed(string key) =>
            (await permissions.GetAccessibleProjectIdsAsync(actor, key, cancellationToken: ct)).ToHashSet();
        var view = await Allowed(ExternalReviewRules.View);
        var add = await Allowed(ExternalReviewRules.Add);
        var edit = await Allowed(ExternalReviewRules.Edit);
        var delete = await Allowed(ExternalReviewRules.Delete);
        var setup = await Allowed(ExternalReviewRules.Setup);
        return projects.ToDictionary(p => p.Id, p => view.Contains(p.Id)
            ? new ExternalReviewPermissions(true, writable.Contains(p.Id) && add.Contains(p.Id), writable.Contains(p.Id) && edit.Contains(p.Id), writable.Contains(p.Id) && delete.Contains(p.Id), writable.Contains(p.Id) && setup.Contains(p.Id), false, writable.Contains(p.Id) && setup.Contains(p.Id), writable.Contains(p.Id) ? null : locked)
            : ExternalReviewPermissions.None);
    }

    private async Task<int> AuthorizeAsync(ApplicationDbContext db, int projectId, string permission, CancellationToken ct)
    {
        var actor = await ActorAsync();
        var admin = await permissions.IsAdministratorAsync(actor, ct);
        if (projectId == 0)
        {
            if (admin && (permission == ExternalReviewRules.View || permission == ExternalReviewRules.Setup)) return actor;
            if (permission != ExternalReviewRules.View || !await (await ViewableProjectsAsync(db, actor, admin, ct)).AnyAsync(ct)) throw Denied();
            return actor;
        }
        var team = await db.Projects.AsNoTracking().Where(p => p.Id == projectId).Select(p => (int?)p.TeamId).SingleOrDefaultAsync(ct);
        if (team is null) throw Denied();
        if (!admin && (!await permissions.HasProjectPermissionAsync(actor, ExternalReviewRules.View, projectId, ct) ||
            (permission != ExternalReviewRules.View &&
                !await permissions.HasProjectPermissionAsync(actor, permission, projectId, ct)))) throw Denied();
        if (permission is ExternalReviewRules.Add or ExternalReviewRules.Edit or ExternalReviewRules.Delete) await RequireWritableProjectAsync(db, projectId, ct);
        return actor;
    }

    private async Task<int> ActorAsync()
    {
        var id = await currentUser.GetUserIdAsync();
        if (!await currentUser.IsAuthenticatedAsync() || id is null or <= 0) throw Denied();
        return id.Value;
    }

    // Apply SQL predicates before constructing immutable option records.
    private static IQueryable<ExternalReviewPhaseOption> PhaseOptions(ApplicationDbContext db, Expression<Func<ExternalReviewPhase, bool>>? filter = null)
    {
        var query = db.ExternalReviewPhases.AsNoTracking();
        if (filter != null) query = query.Where(filter);
        return query.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).Select(p => new ExternalReviewPhaseOption(p.Id, p.Name, p.SortOrder, p.IsActive,
            p.Code, p.ReportLabel, p.Color, p.AutomaticColor, p.RowVersion));
    }
    private static IQueryable<ExternalReviewCategoryOption> CategoryOptions(ApplicationDbContext db, Expression<Func<ExternalReviewPhaseCategory, bool>>? filter = null)
    {
        var query = db.ExternalReviewPhaseCategories.AsNoTracking();
        if (filter != null) query = query.Where(filter);
        return query.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).Select(c => new ExternalReviewCategoryOption(c.Id, c.ReviewPhaseId, c.Code, c.NameJa, c.NameEn, c.SortOrder, c.IsActive, c.RowVersion));
    }
    private static UnauthorizedAccessException Denied() => new("External Review access is required for this project and requested action.");
}
