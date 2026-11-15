using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using ProjectLens.Components.Features.Holiday.Models;
using ProjectLens.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Holiday.Components;

public partial class HolidayBatchEditor
{
    [Parameter] public IReadOnlyList<HolidayEntry> Existing { get; set; } = [];
    [Parameter] public int InitialYear { get; set; }
    [Parameter] public EventCallback<HolidayImportResult> OnSaved { get; set; }
    [Parameter] public EventCallback OnClose { get; set; }
    [Inject] private IHolidayConfigurationService Service { get; set; } = default!;
    [Inject] private ILogger<HolidayBatchEditor> Logger { get; set; } = default!;
    private HolidayBatchDraft draft = default!;
    private DateOnly month;
    private IReadOnlyList<MonthPage> months = [];
    private string name = "", description = "";
    private bool nonWorking = true, busy, review, rangeMode, rangeStarted, stale, completed;
    private string? error;
    private HolidayImportPreview? preview;
    private sealed record MonthPage(DateOnly Month, IReadOnlyList<DateOnly?> Days);
    private IEnumerable<int> Years => Enumerable.Range(Math.Max(1, month.Year - 5), Math.Min(9998, month.Year + 5) - Math.Max(1, month.Year - 5) + 1);
    private int SelectedCount => draft.Selected.Count;
    protected override void OnInitialized()
    {
        draft = new(Existing);
        var today = ExternalReviewRules.Today(DateTimeOffset.UtcNow);
        var year = InitialYear is >= 1 and <= 9998 ? InitialYear : today.Year;
        month = new(year, year == today.Year ? today.Month : 1, 1);
        BuildMonths();
    }
    private void BuildMonths() => months = new[] { month, month.AddMonths(1) }.Select(m =>
    {
        var offset = ((int)m.DayOfWeek + 6) % 7;
        var count = DateTime.DaysInMonth(m.Year, m.Month);
        var cells = ((offset + count + 6) / 7) * 7;
        return new MonthPage(m, Enumerable.Range(0, cells).Select(i => i < offset || i >= offset + count ? (DateOnly?)null : m.AddDays(i - offset)).ToArray());
    }).ToArray();
    private void Move(int direction)
    {
        if (busy) return;
        if (direction < 0 && month.Year == 1 && month.Month == 1 || direction > 0 && month.Year == 9998 && month.Month == 12) return;
        var target = month.AddMonths(direction);
        if (target.Year is < 1 or > 9998) return;
        month = target; BuildMonths();
    }
    private void ChangeYear(ChangeEventArgs args)
    {
        if (busy || !int.TryParse(args.Value?.ToString(), out var year) || year is < 1 or > 9998) return;
        month = new(year, month.Month, 1); BuildMonths();
    }
    private void ShowMonth(int number) { if (busy) return; month = new(month.Year, number, 1); BuildMonths(); }
    private void Select(DateOnly date, MouseEventArgs args)
    {
        if (busy) return;
        error = null;
        try
        {
            draft.Select(date, args.ShiftKey || rangeMode && rangeStarted);
            if (rangeMode) rangeStarted = !rangeStarted;
        }
        catch (InvalidOperationException ex) { error = ex.Message; }
    }
    private void ToggleRange() { rangeMode = !rangeMode; rangeStarted = false; }
    private void RemoveDate(DateOnly date) { draft.RemoveSelected(date); rangeStarted = false; }
    private void RemoveGroup(Guid id) { var editing = draft.EditingGroupId == id; draft.Remove(id); if (editing) ResetSelection(); }
    private void ResetSelection()
    {
        draft.ClearSelection(); name = description = ""; nonWorking = true; rangeStarted = false; error = null;
    }
    private void ApplyGroup()
    {
        error = null;
        try { draft.Apply(name, nonWorking, description); ResetSelection(); }
        catch (InvalidOperationException ex) { error = ex.Message; }
    }
    private void EditGroup(HolidayDateGroup group)
    {
        // Switching groups never silently discards a partly edited selection.
        if (SelectedCount > 0 || draft.EditingGroupId.HasValue) { error = "Finish or clear your current selection before editing another group."; return; }
        draft.Edit(group.Id); name = group.Name; description = group.Description ?? ""; nonWorking = group.IsNonWorkingDay;
        month = new(group.Dates[0].Year, group.Dates[0].Month, 1); BuildMonths(); rangeStarted = false; error = null;
    }
    private string DayTitle(DateOnly date) => draft.Saved(date) is { } saved ? $"{date:d MMM yyyy}: {saved.Name} — already saved; edit it from the holiday list." :
        draft.Group(date) is { } group ? $"{date:d MMM yyyy}: {group.Name}" : $"{date:dddd, d MMMM yyyy}";
    private string DayClass(DateOnly date) => draft.Selected.Contains(date) ? "is-selected" : draft.Saved(date) is not null ? "is-saved" : draft.Group(date) is not null ? "is-grouped" : date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "is-weekend" : "";
    private static string DateSummary(IEnumerable<DateOnly> values)
    {
        var dates = values.Order().ToArray();
        if (dates.Length == 0) return "No dates selected";
        var ranges = new List<string>();
        for (var i = 0; i < dates.Length; i++)
        {
            var start = dates[i]; var end = start;
            while (i + 1 < dates.Length && dates[i + 1].DayNumber == end.DayNumber + 1) end = dates[++i];
            ranges.Add(start == end ? start.ToString("d MMM yyyy") : start.Year == end.Year && start.Month == end.Month
                ? $"{start.Day}–{end:d MMM yyyy}" : $"{start:d MMM yyyy} – {end:d MMM yyyy}");
        }
        return string.Join(" · ", ranges);
    }
    private async Task Review()
    {
        if (busy) return;
        error = null; busy = true;
        try { preview = await Service.PreviewAsync(draft.Rows(), false); stale = false; review = true; }
        catch (Exception ex) { HandleError(ex, "The dates could not be reviewed. Try again."); }
        finally { busy = false; }
    }
    private async Task Save()
    {
        if (busy || stale || completed || preview?.CanImport != true) return;
        busy = true; error = null;
        HolidayImportResult result;
        try { result = await Service.ImportAsync(preview); completed = true; }
        catch (InvalidOperationException) { stale = true; error = "The calendar changed since your review. Refresh the preview to check the latest dates before saving."; return; }
        catch (Exception ex) { HandleError(ex, "The holidays could not be saved. Your groups are still here; try again."); return; }
        finally { busy = false; }
        await OnSaved.InvokeAsync(result);
    }
    private void HandleError(Exception ex, string fallback)
    {
        if (ex is InvalidOperationException or UnauthorizedAccessException) error = ex.Message;
        else { Logger.LogError(ex, "Holiday batch operation failed"); error = fallback; }
    }
}
