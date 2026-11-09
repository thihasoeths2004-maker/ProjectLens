using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.ExternalReview.Models;

// The order and its concurrency snapshot are independent of the category editor's unsaved fields.
public sealed class ExternalReviewCategoryOrderDraft
{
    private List<ExternalReviewCategoryOption> saved = [];
    public IReadOnlyList<ExternalReviewCategoryOption> Items { get; private set; } = [];
    public bool IsDirty => !Items.Select(p => p.Id).SequenceEqual(saved.Select(p => p.Id));
    public int IndexOf(int id)
    {
        for (var index = 0; index < Items.Count; index++) if (Items[index].Id == id) return index;
        return -1;
    }

    public void Load(IEnumerable<ExternalReviewCategoryOption> categories)
    {
        saved = categories.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .Select(p => p with { RowVersion = p.RowVersion?.ToArray() ?? [] }).ToList();
        Reset();
    }

    public void Reset() => Items = saved.ToArray();

    public bool Move(int id, int destination)
    {
        var items = Items.ToList();
        var source = items.FindIndex(p => p.Id == id);
        if (source < 0 || destination < 0 || destination >= items.Count || source == destination) return false;
        var item = items[source]; items.RemoveAt(source); items.Insert(destination, item); Items = items;
        return true;
    }

    // Rebase only our own category save. Other changed/added/deleted server rows must still fail the order snapshot check.
    public void CategorySaved(ExternalReviewCategoryOption category)
    {
        var current = category with { RowVersion = category.RowVersion?.ToArray() ?? [] };
        var savedIndex = saved.FindIndex(p => p.Id == current.Id);
        var items = Items.ToList();
        if (savedIndex < 0) { saved.Add(current); items.Add(current); }
        else { saved[savedIndex] = current; items[items.FindIndex(p => p.Id == current.Id)] = current; }
        Items = items;
    }

    public IReadOnlyList<ExternalReviewCategoryOrderSave> GetOrder() => Items
        .Select(p => new ExternalReviewCategoryOrderSave(p.Id, p.RowVersion?.ToArray() ?? [])).ToArray();
}
