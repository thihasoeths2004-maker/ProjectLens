namespace ProjectLens.Components.Features.ExternalReview.Models;

// Page-local choices survive the existing summary reloads without changing report filters.
public sealed class ExternalReviewBreakdownState
{
    private readonly HashSet<int> expandedPhases = [];
    private bool initialized;
    private int? lastMotherId;
    public bool ShowZeroCategories { get; set; }
    public bool IsExpanded(int phaseId) => expandedPhases.Contains(phaseId);
    public bool AllExpanded(IReadOnlyList<ExternalReviewCategoryGroup> groups) =>
        groups.Count > 0 && groups.All(group => IsExpanded(group.Phase.ReviewPhaseId));

    public void Synchronize(IReadOnlyList<ExternalReviewCategoryGroup> groups, int? motherId)
    {
        expandedPhases.IntersectWith(groups.Select(group => group.Phase.ReviewPhaseId));
        if (motherId.HasValue && (!initialized || lastMotherId != motherId)) expandedPhases.Add(motherId.Value);
        else if (!initialized && groups.FirstOrDefault() is { } first) expandedPhases.Add(first.Phase.ReviewPhaseId);
        initialized = true;
        lastMotherId = motherId;
    }

    public void TogglePhase(int phaseId)
    {
        if (!expandedPhases.Remove(phaseId)) expandedPhases.Add(phaseId);
    }

    public void ToggleAll(IReadOnlyList<ExternalReviewCategoryGroup> groups)
    {
        if (AllExpanded(groups)) expandedPhases.Clear();
        else expandedPhases.UnionWith(groups.Select(group => group.Phase.ReviewPhaseId));
    }
}
