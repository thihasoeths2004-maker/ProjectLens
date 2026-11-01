using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.ExternalReview.Models;

// Keep draft movement separate from saved mappings and their concurrency tokens.
public sealed class ExternalReviewMappingDraft
{
    public IReadOnlyList<ExternalReviewMappingItem> Items { get; private set; } = [];
    public int ChangeCount => Items.Count(item => item.IsChanged);

    public ExternalReviewMappingDraft(IReadOnlyList<ExternalReviewChildOption> children) => Load(children);

    public void Load(IReadOnlyList<ExternalReviewChildOption> children) =>
        Items = children.Select(child => new ExternalReviewMappingItem(child)).ToArray();

    public bool CanMove(int childId, int? motherId, IReadOnlyList<ExternalReviewPhaseOption> phases)
    {
        var item = Items.FirstOrDefault(item => item.Id == childId);
        return item != null && !item.IsLocked && item.ReviewPhaseId != motherId &&
            (!motherId.HasValue || phases.Any(phase => phase.Id == motherId && phase.IsActive));
    }

    public bool TryMove(int childId, int? motherId, IReadOnlyList<ExternalReviewPhaseOption> phases)
    {
        if (!CanMove(childId, motherId, phases)) return false;
        Items.Single(item => item.Id == childId).ReviewPhaseId = motherId;
        return true;
    }

    public void Discard()
    {
        foreach (var item in Items) item.ReviewPhaseId = item.Original.ReviewPhaseId;
    }

    public IReadOnlyList<ExternalReviewMappingSave> GetChanges() => Items.Where(item => item.IsChanged)
        .Select(item => new ExternalReviewMappingSave(item.Id, item.ReviewPhaseId, item.Original.RowVersion.ToArray())).ToArray();
}

public sealed class ExternalReviewMappingItem
{
    public ExternalReviewChildOption Original { get; }
    public int Id => Original.Id;
    public string Name => Original.Name;
    public int? ReviewPhaseId { get; internal set; }
    public bool IsChanged => ReviewPhaseId != Original.ReviewPhaseId;
    public bool IsLocked => Original.FindingCount > 0;

    public ExternalReviewMappingItem(ExternalReviewChildOption original)
    {
        Original = original with { RowVersion = original.RowVersion.ToArray() };
        ReviewPhaseId = original.ReviewPhaseId;
    }
}
