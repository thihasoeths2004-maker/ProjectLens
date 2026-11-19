using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Components.Features.Projects.Components;

public partial class ProjectCalendar
{
    [Parameter] public int ProjectId { get; set; }
    [Inject] private IProjectService Projects { get; set; } = default!;
    [Inject] private IProjectAuthorization Authorization { get; set; } = default!;
    [Inject] private IWorkingCalendarService Calendar { get; set; } = default!;
    [Inject] private ICurrentUserService CurrentUser { get; set; } = default!;
    [Inject] private TimeProvider Clock { get; set; } = default!;
    [Inject] private ILogger<ProjectCalendar> Logger { get; set; } = default!;
    private readonly CancellationTokenSource lifetime = new();
    private readonly string tooltipPrefix = "pc-" + Guid.NewGuid().ToString("N");
    private DateOnly today, month, selected;
    private bool loading, disposed, actual, canTasks, focused, canAllTasks, personalOnly, turningMonth;
    private int turnDirection, pageVersion;
    private bool includeReviews = true;
    private string? error;
    private string userName = "Your";
    private int agendaLimit = 20;
    private List<DateOnly> days = [];
    private List<ProjectCalendarTaskDto> tasks = [];
    private Dictionary<DateOnly, List<WorkingCalendarDto>> holidays = [];
    private Dictionary<DateOnly, List<ProjectCalendarMarker>> events = [];
    private int MonthMarkers => events.Where(p => p.Key.Year == month.Year && p.Key.Month == month.Month).Sum(p => p.Value.Count);
    private bool ShowAllTasks => canAllTasks && !personalOnly;
    private string PersonalCaption => ShowAllTasks ? "Everyone’s tasks in this project, alongside events and days off." :
        userName == "Your" ? "Your assignments, reviews and days off." : $"{userName}’s assignments, reviews and days off.";
    protected override async Task OnInitializedAsync()
    {
        today = ExternalReviewRules.Today(Clock.GetUtcNow());
        month = new(today.Year, today.Month, 1); selected = today;
        await Load();
    }
    private Task Load() => LoadMonth(month);
    private async Task LoadMonth(DateOnly targetMonth, bool animate = false, DateOnly? targetSelection = null)
    {
        if (loading || disposed) return;
        turningMonth = animate && days.Count > 0 && error is null;
        var direction = turningMonth ? targetMonth.CompareTo(month) : 0;
        turnDirection = 0;
        loading = true; error = null;
        if (!turningMonth) { tasks = []; events = []; holidays = []; canAllTasks = false; }
        var nextDays = ProjectCalendarDates.Grid(targetMonth);
        try
        {
            await Authorization.EnsureAsync(ProjectId, "projects.view");
            var nextUserName = await CurrentUser.GetNameAsync() ?? "Your";
            var nextCanTasks = await Authorization.CanAsync(ProjectId, "tasks.view");
            var nextCanAllTasks = nextCanTasks && await Authorization.CanAsync(ProjectId, "tasks.create");
            var entries = await Calendar.GetCalendarExceptionsAsync(nextDays[0].ToDateTime(TimeOnly.MinValue), nextDays[^1].ToDateTime(TimeOnly.MaxValue));
            lifetime.Token.ThrowIfCancellationRequested();
            var nextHolidays = entries.GroupBy(e => DateOnly.FromDateTime(e.Date)).ToDictionary(g => g.Key, g => g.ToList());
            var nextTasks = nextCanTasks
                ? await Projects.GetCalendarTasksAsync(ProjectId, nextDays[0], nextDays[^1], !nextCanAllTasks || personalOnly, lifetime.Token)
                : [];
            lifetime.Token.ThrowIfCancellationRequested();
            var animatePage = turningMonth && nextCanTasks == canTasks && nextCanAllTasks == canAllTasks;
            // Commit the new month together, keeping the previous page intact during the read.
            month = targetMonth; selected = targetSelection ?? selected; days = nextDays;
            userName = nextUserName; canTasks = nextCanTasks; canAllTasks = nextCanAllTasks;
            tasks = nextTasks; holidays = nextHolidays;
            Rebuild();
            if (turningMonth) { turnDirection = animatePage ? direction : 0; pageVersion++; }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (UnauthorizedAccessException) { ClearTaskData(); error = "Your access to this project calendar could not be verified."; }
        catch (Exception ex) { ClearTaskData(); Logger.LogError(ex, "Project calendar could not load for {ProjectId}", ProjectId); error = "The calendar could not be loaded. Select Refresh to try again."; }
        finally { loading = false; turningMonth = false; if (disposed) lifetime.Dispose(); }
    }
    private void ClearTaskData() { tasks = []; events = []; holidays = []; canTasks = false; canAllTasks = false; }
    private Task Move(int direction) => LoadMonth(month.AddMonths(direction), true, month.AddMonths(direction));
    private Task GoToday() => LoadMonth(new(today.Year, today.Month, 1), today.Year != month.Year || today.Month != month.Month, today);
    private void SetMode(bool value) { if (loading) return; actual = value; Rebuild(); }
    private async Task SetScope(bool value) { if (loading || personalOnly == value) return; personalOnly = value; await Load(); }
    private void Rebuild() { events = ProjectCalendarDates.Markers(tasks, actual, includeReviews, ShowAllTasks).Where(m => days.Contains(m.Date)).GroupBy(m => m.Date).ToDictionary(g => g.Key, g => g.ToList()); agendaLimit = 20; }
    private void SelectDay(DateOnly day) { if (loading) return; selected = day; agendaLimit = 20; }
    private void HandleKeyDown(KeyboardEventArgs args) { if (args.Key == "Escape") focused = false; }
    private List<ProjectCalendarMarker> Events(DateOnly day) => events.GetValueOrDefault(day) ?? [];
    private List<WorkingCalendarDto> Holidays(DateOnly day) => holidays.GetValueOrDefault(day) ?? [];
    private static bool Weekend(DateOnly day) => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
    private string DayDescription(DateOnly day) => $"{day:dddd, d MMMM yyyy}. " + (Weekend(day) ? "Regular day off. " : "") +
        string.Join(" ", Holidays(day).Select(h => $"{CalendarEntryDisplay.Label(h.IsNonWorkingDay)}: {h.Name}. {(h.IsNonWorkingDay ? "Day off." : "Regular working-day rules.")} {h.Description}")) + $" {Events(day).Count} task date markers. Select for details.";
    private string EventLabel(ProjectCalendarMarker marker) => actual ? marker.IsStart ? "Actual start" : "Actual finish" : marker.IsStart ? "Planned start" : "Planned end / due";
    private static string Role(ProjectCalendarTaskDto task) => task.AssignedToMe && task.ReviewByMe ? "Assigned to you · Your review" : task.AssignedToMe ? "Assigned to you" : task.ReviewByMe ? "Your review" : "Project task";
    private static string Assignee(ProjectCalendarTaskDto task) => string.IsNullOrWhiteSpace(task.Assignee) ? "Unassigned" : task.Assignee;
    private static string Status(byte status) => WBSProgressTaskQuery.Label(WBSProgressTaskQuery.StatusCategory(status));
    private static string Short(string value) => value.Length <= 180 ? value : value[..177] + "…";
    private string TaskHref(ProjectCalendarTaskDto task) => $"/task-details?project={ProjectId}&task={task.TaskId}&phase={task.ProjectPhaseId}";
    public void Dispose() { if (disposed) return; disposed = true; lifetime.Cancel(); if (!loading) lifetime.Dispose(); }
}
