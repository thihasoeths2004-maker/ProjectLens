using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services;

public sealed partial class ExternalReviewService
{
    public async Task<ExternalReviewExportData> GetExportAsync(ExternalReviewFilter filter, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var actor = await AuthorizeAsync(db, filter.ProjectId, ExternalReviewRules.View, cancellationToken);
        var scope = await ReviewScopeAsync(db, filter.ProjectId, actor, cancellationToken, filter.Lifecycle, filter.Scope);
        // Reuse the exact register predicates, including drill selection, without Skip/Take paging.
        var rows = await Filter(scope, filter).OrderByDescending(r => r.ReviewDate)
            .ThenBy(r => r.Project.Name).ThenBy(r => r.ReviewNo).ThenBy(r => r.Id)
            .Select(r => new ExternalReviewExportRow(r.Id, r.ProjectId, r.Project.Team.Name, r.Project.Name,
                r.ReviewNo, r.ReviewDate,
                r.PhaseMapping.ReviewPhase.ReportLabel != null && r.PhaseMapping.ReviewPhase.ReportLabel != ""
                    ? r.PhaseMapping.ReviewPhase.ReportLabel : r.PhaseMapping.ReviewPhase.Name,
                r.ProjectPhase.PhaseMaster.Name, r.TaskDetail.Task.Name, r.Member.Name,
                r.ReviewPhaseCategory.NameJa, r.ReviewPhaseCategory.NameEn, r.ReviewPoint, r.Remark, r.TaskDetailId))
            .Take(ExternalReviewExportData.MaximumRows + 1).ToListAsync(cancellationToken);
        if (rows.Count > ExternalReviewExportData.MaximumRows)
            throw new InvalidOperationException("Too many reviews for one Excel worksheet. Narrow the filters and export again.");
        if (rows.Count == 0)
            throw new InvalidOperationException("No reviews match the current filters. Refresh the results and try again.");

        var scopeName = filter.ProjectId == 0 ? "All accessible projects"
            : await db.Projects.Where(p => p.Id == filter.ProjectId).Select(p => p.Name).SingleAsync(cancellationToken);
        var labels = new List<string> { "Project view: " + (filter.Scope?.ToString() ?? filter.Lifecycle?.ToString() ?? "All authorized statuses") };
        if (filter.ReviewPhaseId is int phaseId)
        {
            var name = await db.ExternalReviewPhases.Where(p => p.Id == phaseId).Select(p => p.Name).SingleOrDefaultAsync(cancellationToken);
            labels.Add($"Standard review phase: {name ?? "Selected phase"}");
        }
        if (filter.ProjectPhaseId is int projectPhaseId)
        {
            // Resolve project-specific names only within the already authorized scope.
            var name = await scope.Where(r => r.ProjectPhaseId == projectPhaseId)
                .Select(r => r.ProjectPhase.PhaseMaster.Name).FirstOrDefaultAsync(cancellationToken);
            labels.Add($"Project phase: {name ?? "Selected phase"}");
        }
        if (!string.IsNullOrWhiteSpace(filter.Search)) labels.Add($"Search: {filter.Search.Trim()}");
        if (filter.Drill is { } drill)
        {
            labels.Add(string.Create(CultureInfo.InvariantCulture, $"Selected period: {drill.Start:dd MMM yyyy} – {drill.End:dd MMM yyyy}"));
            if (drill.ReviewPhaseId is int drillPhase)
                labels.Add("Selected standard review phase: " + await db.ExternalReviewPhases.Where(p => p.Id == drillPhase)
                    .Select(p => p.Name).SingleOrDefaultAsync(cancellationToken));
            if (drill.CategoryId is int category)
                labels.Add("Selected category: " + await db.ExternalReviewPhaseCategories.Where(c => c.Id == category)
                    .Select(c => c.NameJa).SingleOrDefaultAsync(cancellationToken));
        }
        return new(filter, scopeName, labels.Count == 0 ? "None" : string.Join(" · ", labels), clock.GetUtcNow(), rows);
    }
}
