using ProjectLens.Shared.Constants;

namespace ProjectLens.Components.Features.ExternalReview.Models;

public enum ExternalReviewDatePreset { ThisWeek, ThisMonth, LastMonth }

// Keep draft dates separate so only Apply changes the report's date boundaries.
public sealed class ExternalReviewDateFilter
{
    public DateTime? From { get; set; }
    public DateTime? Through { get; set; }
    public DateOnly AppliedFrom { get; private set; }
    public DateOnly AppliedThrough { get; private set; }
    public bool HasPendingChanges => From?.Date != AppliedFrom.ToDateTime(TimeOnly.MinValue)
        || Through?.Date != AppliedThrough.ToDateTime(TimeOnly.MinValue);

    public ExternalReviewDateFilter(DateOnly today) { Reset(today); Apply(); }

    public string? Error
    {
        get
        {
            if (From is null || Through is null) return "Choose both From and Through dates.";
            if (From.Value.Date > Through.Value.Date) return "From date must be on or before Through date.";
            try { ExternalReviewRules.ValidateRange(DateOnly.FromDateTime(From.Value), DateOnly.FromDateTime(Through.Value)); }
            catch (InvalidOperationException ex) { return ex.Message; }
            return null;
        }
    }

    public void Reset(DateOnly today) => Set(new DateOnly(today.Year, today.Month, 1).AddMonths(-2), today);

    public bool IsDefault(DateOnly today) => !HasPendingChanges
        && AppliedFrom == new DateOnly(today.Year, today.Month, 1).AddMonths(-2) && AppliedThrough == today;

    public void Select(ExternalReviewDatePreset preset, DateOnly today)
    {
        var first = new DateOnly(today.Year, today.Month, 1);
        var start = preset switch
        {
            ExternalReviewDatePreset.ThisWeek => ExternalReviewRules.Monday(today),
            ExternalReviewDatePreset.ThisMonth => first,
            ExternalReviewDatePreset.LastMonth => first.AddMonths(-1),
            _ => throw new ArgumentOutOfRangeException(nameof(preset))
        };
        var end = preset switch
        {
            ExternalReviewDatePreset.ThisWeek => start.AddDays(6),
            ExternalReviewDatePreset.ThisMonth => first.AddMonths(1).AddDays(-1),
            _ => first.AddDays(-1)
        };
        Set(start, end);
    }

    public bool IsSelected(ExternalReviewDatePreset preset, DateOnly today)
    {
        var comparison = new ExternalReviewDateFilter(today);
        comparison.Select(preset, today);
        return From?.Date == comparison.From && Through?.Date == comparison.Through;
    }

    public void Apply()
    {
        if (Error is { } error) throw new InvalidOperationException(error);
        AppliedFrom = DateOnly.FromDateTime(From!.Value);
        AppliedThrough = DateOnly.FromDateTime(Through!.Value);
    }

    private void Set(DateOnly start, DateOnly end)
    {
        From = start.ToDateTime(TimeOnly.MinValue);
        Through = end.ToDateTime(TimeOnly.MinValue);
    }
}
