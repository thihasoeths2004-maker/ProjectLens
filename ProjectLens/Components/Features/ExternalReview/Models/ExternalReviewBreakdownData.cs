using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.ExternalReview.Models;

// Reuse filtered summary counts for both matrices; no additional queries or filter state.
public sealed class ExternalReviewBreakdownData
{
    public IReadOnlyList<ExternalReviewCategoryGroup> Groups { get; }
    public IReadOnlyList<ExternalReviewBreakdownRow> Phases { get; }

    public ExternalReviewBreakdownData(ExternalReviewSummary summary, int? motherId = null)
    {
        var categories = summary.Categories.ToLookup(category => category.ReviewPhaseId);
        Groups = summary.Phases.Where(phase => !motherId.HasValue || phase.Id == motherId)
            .OrderBy(phase => phase.SortOrder).ThenBy(phase => phase.Id)
            .Select(phase => new ExternalReviewCategoryGroup(
                new(phase.Id, null, phase.Name, null, null, phase.IsActive,
                    summary.Periods.Select(period => period.MotherCounts.GetValueOrDefault(phase.Id)).ToArray()),
                categories[phase.Id].OrderBy(category => category.SortOrder).ThenBy(category => category.Code).ThenBy(category => category.Id)
                    .Select(category => new ExternalReviewBreakdownRow(phase.Id, category.Id, category.PrimaryName, category.SecondaryName,
                        category.Code, category.IsActive,
                        summary.Periods.Select(period => period.CategoryCounts.GetValueOrDefault(category.Id)).ToArray())).ToArray()))
            .ToArray();
        Phases = Groups.Select(group => group.Phase).ToArray();
    }
}

public sealed record ExternalReviewCategoryGroup(ExternalReviewBreakdownRow Phase,
    IReadOnlyList<ExternalReviewBreakdownRow> Categories);

// Keep period positions, totals and drill targets together, including historical inactive categories.
public sealed record ExternalReviewBreakdownRow(int ReviewPhaseId, int? CategoryId, string Name,
    string? English, string? Code, bool IsActive, IReadOnlyList<int> Counts)
{
    public int Total { get; } = Counts.Sum();
    public ExternalReviewDrill ToDrill(ExternalReviewPeriod period) => new(period.Start, period.End, ReviewPhaseId, CategoryId);
}
