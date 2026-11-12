using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Domain.Enums;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;
namespace ProjectLens.Application.Services;
public sealed partial class ExternalReviewService
{
    private static IQueryable<Project> ApplyScope(IQueryable<Project> projects, ProjectLifecycleView? lifecycle, ExternalReviewScope? scope)
    {
        if (lifecycle.HasValue && scope.HasValue) throw new ArgumentException("Choose one External Review scope.");
        if (lifecycle.HasValue) return projects.Where(ProjectLifecycleRules.Predicate(lifecycle.Value));
        return scope switch
        {
            null => projects,
            ExternalReviewScope.Working => projects.Where(p => p.ArchivedAtUtc == null && (p.Status == ProjectStatus.OnHold || p.Status == ProjectStatus.Active && p.IsActive)),
            ExternalReviewScope.History => projects.Where(p => p.ArchivedAtUtc == null && (p.Status == ProjectStatus.Completed || p.Status == ProjectStatus.Cancelled)),
            ExternalReviewScope.Preparation => projects.Where(p => p.ArchivedAtUtc == null && (p.Status == ProjectStatus.Inactive || p.Status == ProjectStatus.Active && !p.IsActive)),
            _ => throw new ArgumentException("Choose a valid External Review scope.")
        };
    }
    // HOLDLOCK retains the project read through commit, including with snapshot options enabled.
    private static async Task RequireWritableProjectAsync(ApplicationDbContext db, int projectId, CancellationToken ct)
    {
        var query = db.Database.IsSqlServer()
            ? db.Projects.FromSqlInterpolated($"SELECT * FROM [Projects] WITH (HOLDLOCK) WHERE [Id] = {projectId}")
            : db.Projects.Where(p => p.Id == projectId);
        var project = await query.AsNoTracking().SingleOrDefaultAsync(ct);
        if (project == null || project.ArchivedAtUtc != null ||
            !(project.Status == ProjectStatus.OnHold || project.Status == ProjectStatus.Active && project.IsActive))
            throw new InvalidOperationException("This project's reviews and phase mappings are read-only. Refresh to see its current status.");
    }
}
