using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services;

public enum ScheduleChange { Start, End, Hours }

public static class TaskPhaseScheduleCalculator
{
    public static async Task RecalculateAsync(TaskPhaseCreateDto phase, bool actual, ScheduleChange change,
        IWorkingCalendarService calendar, int projectId, Func<bool>? isCurrent = null)
    {
        bool Enabled() => phase.IsIncluded && (actual ? phase.AutoCalculateActual : phase.AutoCalculatePlan);
        if (!Enabled()) return;
        var start = actual ? phase.ActualStartDate : phase.PlanStartDate;
        var end = actual ? phase.ActualEndDate : phase.PlanEndDate;
        var hours = actual ? phase.ActualManHours : phase.ManHours;
        if (!start.HasValue) return;

        if (change != ScheduleChange.End && hours is > 0)
        {
            var calculatedEnd = await calendar.CalculateEndDateAsync(start.Value.Date, hours.Value, projectId);
            if (!Enabled() || isCurrent?.Invoke() == false) return;
            if (actual) phase.ActualEndDate = calculatedEnd;
            else phase.PlanEndDate = calculatedEnd;
        }
        else if (change != ScheduleChange.Hours && end.HasValue && end.Value.Date >= start.Value.Date)
        {
            var calculatedHours = await calendar.CalculateManHoursAsync(start.Value.Date, end.Value.Date, projectId);
            if (!Enabled() || isCurrent?.Invoke() == false) return;
            if (actual) phase.ActualManHours = calculatedHours;
            else phase.ManHours = calculatedHours;
        }
    }
}
