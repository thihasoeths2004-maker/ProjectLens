using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Shared;

public partial class WorkDatePicker
{
    [Parameter] public string DateFormat { get; set; } = "dd MMM yyyy";
    [Parameter] public DateTime? Min { get; set; }
    [Parameter] public DateTime? Max { get; set; }
    [Parameter] public bool ShowTime { get; set; }
    [Parameter] public bool AllowClear { get; set; } = true;
    [Parameter] public IReadOnlyDictionary<string, object>? InputAttributes { get; set; }
    [Parameter] public CalendarDateCache? CalendarCache { get; set; }
    [CascadingParameter] public CalendarDateCache? SharedCalendarCache { get; set; }
    [Inject] private IWorkingCalendarService Calendar { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private TimeProvider Clock { get; set; } = default!;
    [Inject] private ILogger<WorkDatePicker> Logger { get; set; } = default!;

    private readonly string popupId = "work-date-" + Guid.NewGuid().ToString("N");
    private readonly CalendarDateCache localCache = new();
    private ElementReference anchor, popup;
    private IJSObjectReference? module;
    private DotNetObjectReference<WorkDatePicker>? reference;
    private bool isOpen, pendingOpen, pendingFocus, loading, calendarError, disposed;
    private long requestVersion;
    private DateOnly today, month, focusDay;
    private IReadOnlyList<DateOnly?> days = [];
    private IReadOnlyDictionary<DateOnly, IReadOnlyList<WorkingCalendarDto>> dates = new Dictionary<DateOnly, IReadOnlyList<WorkingCalendarDto>>();
    private object? Attribute(string name) => InputAttributes?.GetValueOrDefault(name) ?? Attributes?.GetValueOrDefault(name);
    private Dictionary<string, object> ButtonAttributes => (Attributes ?? new Dictionary<string, object>())
        .Concat(InputAttributes ?? new Dictionary<string, object>()).GroupBy(pair => pair.Key)
        .ToDictionary(group => group.Key, group => group.Last().Value);
    private string InputId => Attribute("id")?.ToString() ?? Name ?? popupId + "-input";
    private string AccessibleLabel => Attribute("aria-label")?.ToString() ?? Name ?? Placeholder ?? "Select date";
    private bool InRange(DateOnly date) => (!Min.HasValue || date >= DateOnly.FromDateTime(Min.Value)) &&
        (!Max.HasValue || date <= DateOnly.FromDateTime(Max.Value));
    private DateOnly Clamp(DateOnly date) => Min.HasValue && date < DateOnly.FromDateTime(Min.Value) ? DateOnly.FromDateTime(Min.Value) :
        Max.HasValue && date > DateOnly.FromDateTime(Max.Value) ? DateOnly.FromDateTime(Max.Value) : date;
    public override ValueTask FocusAsync() => anchor.FocusAsync();
    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private bool IsSelected(DateOnly date) => Value.HasValue && DateOnly.FromDateTime(Value.Value) == date;
    private IReadOnlyList<WorkingCalendarDto> Entries(DateOnly date) => dates.GetValueOrDefault(date) ?? [];
    private string Kind(DateOnly date) => Entries(date).Any(e => e.IsNonWorkingDay) ? "is-holiday" : Entries(date).Count > 0 ? "is-event" :
        date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "is-weekend" : "";
    private string DayLabel(DateOnly date) => $"{date:dddd, d MMMM yyyy}" +
        (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? ". Weekend" : "") +
        string.Concat(Entries(date).Select(e => $". {CalendarEntryDisplay.Label(e.IsNonWorkingDay)}: {e.Name}. {e.Description}"));

    private async Task OpenAsync()
    {
        if (Disabled || disposed) return;
        if (isOpen) { await CloseAsync(); return; }
        today = ExternalReviewRules.Today(Clock.GetUtcNow());
        focusDay = Clamp(Value.HasValue ? DateOnly.FromDateTime(Value.Value) : today);
        month = new(focusDay.Year, focusDay.Month, 1);
        BuildDays(); isOpen = pendingOpen = true;
        await InvokeAsync(StateHasChanged);
        await LoadDatesAsync();
    }
    private void BuildDays()
    {
        var offset = ((int)month.DayOfWeek + 6) % 7;
        var first = month.DayNumber - offset;
        days = Enumerable.Range(0, 42).Select(i => first + i is >= 0 && first + i <= DateOnly.MaxValue.DayNumber
            ? (DateOnly?)DateOnly.FromDayNumber(first + i) : null).ToArray();
    }
    private async Task LoadDatesAsync(bool refresh = false)
    {
        var version = ++requestVersion;
        loading = true; calendarError = false;
        try
        {
            var result = await (CalendarCache ?? SharedCalendarCache ?? localCache).LoadAsync(month.Year, Calendar, refresh);
            if (version == requestVersion && !disposed && isOpen) dates = result;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Task date picker calendar details could not load");
            if (version == requestVersion && !disposed && isOpen) { dates = new Dictionary<DateOnly, IReadOnlyList<WorkingCalendarDto>>(); calendarError = true; }
        }
        finally { if (version == requestVersion && !disposed) loading = false; }
    }
    private Task RefreshAsync() => LoadDatesAsync(refresh: true);
    private async Task ShowMonthAsync(DateOnly target, bool focus = false)
    {
        if (disposed || !isOpen || Disabled) return;
        focusDay = target; month = new(target.Year, target.Month, 1); pendingFocus = focus;
        BuildDays(); await LoadDatesAsync();
    }
    private Task MoveMonthAsync(int direction)
    {
        try { return ShowMonthAsync(focusDay.AddMonths(direction)); }
        catch (ArgumentOutOfRangeException) { return Task.CompletedTask; }
    }
    private Task ChangeMonthAsync(ChangeEventArgs args) => int.TryParse(args.Value?.ToString(), out var number) && number is >= 1 and <= 12
        ? ShowMonthAsync(new(month.Year, number, Math.Min(focusDay.Day, DateTime.DaysInMonth(month.Year, number)))) : Task.CompletedTask;
    private Task ChangeYearAsync(ChangeEventArgs args) => int.TryParse(args.Value?.ToString(), out var year) && year is >= 1 and <= 9999
        ? ShowMonthAsync(new(year, month.Month, Math.Min(focusDay.Day, DateTime.DaysInMonth(year, month.Month)))) : Task.CompletedTask;

    [JSInvokable] public async Task MoveFocus(string dateText, string key)
    {
        if (!isOpen || disposed || Disabled || !DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var current)) return;
        DateOnly target;
        try
        {
            var weekday = ((int)current.DayOfWeek + 6) % 7;
            target = key switch {
                "ArrowLeft" => current.AddDays(-1), "ArrowRight" => current.AddDays(1),
                "ArrowUp" => current.AddDays(-7), "ArrowDown" => current.AddDays(7),
                "Home" => current.AddDays(-weekday), "End" => current.AddDays(6 - weekday),
                "PageUp" => current.AddMonths(-1), "PageDown" => current.AddMonths(1), _ => current };
        }
        catch (ArgumentOutOfRangeException) { return; }
        await ShowMonthAsync(Clamp(target), focus: true);
        if (!disposed) await InvokeAsync(StateHasChanged);
    }
    [JSInvokable] public Task PopoverClosed()
    {
        if (disposed) return Task.CompletedTask;
        ++requestVersion; isOpen = pendingOpen = pendingFocus = loading = false;
        return InvokeAsync(StateHasChanged);
    }
    private async Task ChooseAsync(DateOnly? date)
    {
        if (Disabled || disposed || !isOpen || (date.HasValue && !InRange(date.Value)) || (!date.HasValue && !AllowClear)) return;
        var selected = date?.ToDateTime(ShowTime && Value.HasValue ? TimeOnly.FromDateTime(Value.Value) : TimeOnly.MinValue,
            ShowTime && Value.HasValue ? Value.Value.Kind : DateTimeKind.Unspecified);
        await CloseAsync();
        await SetValueAsync(selected);
    }
    private async Task SetValueAsync(DateTime? selected)
    {
        Value = selected;
        await ValueChanged.InvokeAsync(Value);
        NotifyFieldChanged(Value);
        await Change.InvokeAsync(Value);
    }
    private Task ChangeTimeAsync(ChangeEventArgs args)
    {
        if (Disabled || disposed || !isOpen || !ShowTime || !Value.HasValue ||
            !TimeOnly.TryParse(args.Value?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return Task.CompletedTask;
        return SetValueAsync(DateOnly.FromDateTime(Value.Value).ToDateTime(time, Value.Value.Kind));
    }
    private async Task CloseAsync()
    {
        ++requestVersion; isOpen = pendingOpen = pendingFocus = loading = false;
        if (module is not null)
        {
            try { await module.InvokeVoidAsync("close", popup, true); }
            catch (JSDisconnectedException) { }
            catch (JSException ex) { Logger.LogDebug(ex, "Date picker closed after browser state changed"); }
        }
    }
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!isOpen || disposed) return;
        try
        {
            module ??= await JS.InvokeAsync<IJSObjectReference>("import", "./Components/Shared/WorkDatePicker.razor.js");
            if (disposed || !isOpen) return;
            if (pendingOpen)
            {
                pendingOpen = false; reference ??= DotNetObjectReference.Create(this);
                var shown = await module.InvokeAsync<bool>("open", anchor, popup, reference, Iso(focusDay));
                if (!shown) await PopoverClosed();
            }
            else
            {
                await module.InvokeVoidAsync("position", anchor, popup);
                if (pendingFocus) { pendingFocus = false; await module.InvokeVoidAsync("focusDay", popup, Iso(focusDay)); }
            }
        }
        catch (JSDisconnectedException) { }
        catch (JSException ex) { Logger.LogDebug(ex, "Date picker browser update was interrupted"); }
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true; ++requestVersion;
        base.Dispose();
        try { if (module is not null) { await module.InvokeVoidAsync("detach", popup); await module.DisposeAsync(); } }
        catch (JSDisconnectedException) { }
        catch (JSException) { }
        reference?.Dispose();
    }
}
