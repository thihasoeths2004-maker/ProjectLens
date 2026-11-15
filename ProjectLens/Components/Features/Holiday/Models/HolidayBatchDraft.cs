using System.Globalization;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Holiday.Models;

public sealed record HolidayDateGroup(Guid Id, string Name, bool IsNonWorkingDay, string? Description, IReadOnlyList<DateOnly> Dates);

// Local draft only. Preview/save still pass through the existing authorized bulk service.
public sealed class HolidayBatchDraft(IEnumerable<HolidayEntry> existing)
{
    private readonly Dictionary<DateOnly, HolidayEntry> saved = existing.GroupBy(e => DateOnly.FromDateTime(e.Date)).ToDictionary(g => g.Key, g => g.First());
    private readonly List<HolidayDateGroup> groups = [];
    private readonly Dictionary<DateOnly, HolidayDateGroup> groupedDates = [];
    private readonly HashSet<DateOnly> selected = [];
    public IReadOnlyList<HolidayDateGroup> Groups => groups;
    public IReadOnlySet<DateOnly> Selected => selected;
    public Guid? EditingGroupId { get; private set; }
    public DateOnly? RangeAnchor { get; private set; }
    public int TotalDates => groups.Sum(g => g.Dates.Count);
    public HolidayEntry? Saved(DateOnly date) => saved.GetValueOrDefault(date);
    public HolidayDateGroup? Group(DateOnly date) => groupedDates.GetValueOrDefault(date);
    public bool CanSelect(DateOnly date) => !saved.ContainsKey(date) && (Group(date) is not { } group || group.Id == EditingGroupId);

    public void Select(DateOnly date, bool extendRange = false)
    {
        if (!CanSelect(date)) return;
        if (extendRange && RangeAnchor is { } anchor)
        {
            var first = Math.Min(anchor.DayNumber, date.DayNumber);
            var count = Math.Abs(anchor.DayNumber - date.DayNumber) + 1;
            if (count > HolidayRules.MaxImportRows) throw new InvalidOperationException($"Select up to {HolidayRules.MaxImportRows} dates in one batch.");
            var dates = Enumerable.Range(first, count).Select(DateOnly.FromDayNumber).Where(CanSelect).ToArray();
            CheckLimit(selected.Union(dates).Count());
            selected.UnionWith(dates);
        }
        else if (!selected.Remove(date))
        {
            CheckLimit(selected.Count + 1);
            selected.Add(date);
        }
        RangeAnchor = date;
    }

    public void RemoveSelected(DateOnly date) { selected.Remove(date); if (RangeAnchor == date) RangeAnchor = null; }
    public void ClearSelection() { selected.Clear(); EditingGroupId = null; RangeAnchor = null; }
    private void CheckLimit(int selectionCount)
    {
        if (groups.Where(g => g.Id != EditingGroupId).Sum(g => g.Dates.Count) + selectionCount > HolidayRules.MaxImportRows)
            throw new InvalidOperationException($"Select up to {HolidayRules.MaxImportRows} dates in one batch.");
    }
    public void Apply(string name, bool nonWorking, string? description)
    {
        if (selected.Count == 0) throw new InvalidOperationException("Select at least one date for this group.");
        var values = HolidayRules.Normalize(new(selected.Min().ToDateTime(TimeOnly.MinValue), name, nonWorking, description));
        var errors = HolidayRules.Validate(values);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
        CheckLimit(selected.Count);
        var group = new HolidayDateGroup(EditingGroupId ?? Guid.NewGuid(), values.Name!, nonWorking, values.Description, selected.Order().ToArray());
        var index = groups.FindIndex(g => g.Id == group.Id);
        if (index < 0) groups.Add(group); else groups[index] = group;
        Reindex(); ClearSelection();
    }
    public HolidayDateGroup Edit(Guid id)
    {
        var group = groups.Single(g => g.Id == id);
        ClearSelection(); EditingGroupId = id; selected.UnionWith(group.Dates);
        return group;
    }
    public void Remove(Guid id)
    {
        groups.RemoveAll(g => g.Id == id);
        if (EditingGroupId == id) ClearSelection();
        Reindex();
    }
    private void Reindex()
    {
        groupedDates.Clear();
        foreach (var group in groups)
            foreach (var date in group.Dates) groupedDates.Add(date, group);
    }
    public IReadOnlyList<HolidayImportRow> Rows()
    {
        if (groups.Count == 0) throw new InvalidOperationException("Add at least one holiday group before reviewing.");
        if (selected.Count > 0 || EditingGroupId.HasValue) throw new InvalidOperationException("Add or finish the selected group before reviewing.");
        return groups.SelectMany(g => g.Dates.Select(date => (Group: g, Date: date))).OrderBy(r => r.Date)
            .Select((r, index) => new HolidayImportRow(index + 2, r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                new(r.Date.ToDateTime(TimeOnly.MinValue), r.Group.Name, r.Group.IsNonWorkingDay, r.Group.Description), [])).ToArray();
    }
}
