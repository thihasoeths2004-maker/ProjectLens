using Microsoft.AspNetCore.Components;
using ProjectLens.Application.Interfaces.Services;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.Tasks.Components;

public class WBSDatePicker : RadzenDatePicker<DateTime?>
{
    [Inject] public IWorkingCalendarService WorkingCalendar { get; set; } = default!;
    [CascadingParameter] public WBSCalendarHighlights? CalendarHighlights { get; set; }
    private readonly WBSCalendarHighlights localCalendar = new();
    private HashSet<DateTime> holidays = [];
    private int loadedYear;
    private long requestVersion;

    protected override void OnInitialized()
    {
        base.OnInitialized();
        DateRender = args => WBSCalendarHighlights.Render(args, holidays);
        CurrentDateChanged = EventCallback.Factory.Create<DateTime>(this, LoadCalendarAsync);
    }

    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync();
        if (loadedYear == 0) await LoadCalendarAsync(Value is DateTime date ? date : InitialViewDate ?? DateTime.Today);
    }

    private async Task LoadCalendarAsync(DateTime date)
    {
        var version = ++requestVersion;
        if (loadedYear == date.Year) return;
        var requestedYear = date.Year;
        var result = await (CalendarHighlights ?? localCalendar).LoadAsync(requestedYear, WorkingCalendar);
        if (version != requestVersion) return;
        holidays = result;
        loadedYear = requestedYear;
    }
}
