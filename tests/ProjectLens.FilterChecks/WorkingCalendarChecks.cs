using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

internal static class WorkingCalendarChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var start = new DateTime(2026, 1, 1);
        var end = start.AddDays(4);
        WorkingCalendarDto Entry(DateTime date, bool excluded) => new()
        {
            Date = date, IsNonWorkingDay = excluded, Name = "Calendar entry"
        };
        var calendar = new List<WorkingCalendarDto>
        {
            Entry(start, true), Entry(start.AddHours(12), true), // Same holiday, counted once.
            Entry(start.AddDays(1), false),
            Entry(start.AddDays(2), true), // Saturday, already excluded.
            Entry(start.AddDays(3), false), // Sunday cannot be made working by a zero flag.
            Entry(start.AddDays(-1), true), Entry(end.AddDays(1), true)
        };
        check(WBSProgressCalculator.CountWorkingDays(start, end, calendar) == 2,
            "Working-day counts exclude flagged holidays and weekends without duplicate or out-of-range subtraction");
        check(WorkingDayCalculator.GetWorkingDays(start, end, calendar).SequenceEqual([start.AddDays(1), end]),
            "Calendar entries marked zero keep weekdays working and do not reopen weekends");
        check(WorkingDayCalculator.CountWorkingDays(start, start, calendar) == 0 &&
              WorkingDayCalculator.CountWorkingDays(end, end, calendar) == 1,
            "Inclusive start and end dates are excluded only when weekends or flagged holidays");
        check(WorkingDayCalculator.CountWorkingDays(start.AddHours(23), start.AddHours(1), calendar) == 0 &&
              WorkingDayCalculator.GetWorkingDays(end.AddHours(23), end.AddHours(1), calendar).SequenceEqual([end]),
            "Calendar arithmetic compares whole dates rather than stored times");
        check(WorkingDayCalculator.CountWorkingDays(end, start, calendar) == 0 &&
              WorkingDayCalculator.GetWorkingDays(end, start, calendar).Count == 0,
            "Reversed date ranges contain no working days");
        check(WorkingDayCalculator.CountWorkingDays(DateTime.MaxValue, DateTime.MaxValue,
                  [Entry(DateTime.MaxValue, true)]) == 0 &&
              WorkingDayCalculator.GetWorkingDays(DateTime.MaxValue, DateTime.MaxValue).Count == 1,
            "Holiday and working-day calculations handle the maximum date without overflow");

        var referenceMatches = true;
        for (var offset = 0; offset < 14; offset++)
            for (var length = 0; length < 35; length++)
            {
                var from = start.AddDays(offset - 7);
                var to = from.AddDays(length);
                var expected = Enumerable.Range(0, length + 1).Select(day => from.AddDays(day))
                    .Count(date => date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) &&
                        !calendar.Any(entry => entry.IsNonWorkingDay && entry.Date.Date == date));
                referenceMatches &= WorkingDayCalculator.CountWorkingDays(from, to, calendar) == expected &&
                    WorkingDayCalculator.GetWorkingDays(from, to, calendar).Count == expected;
            }
        check(referenceMatches, "Holiday-aware counts and lists agree with 490 independent daily reference ranges");

        var repository = new CalendarRepository(calendar);
        var service = new WorkingCalendarService(repository, new Settings());
        check(!await service.IsWorkingDayAsync(start) && await service.IsNonWorkingDayAsync(start.AddHours(15)),
            "Single-date service checks use the holiday Date and true flag");
        check(await service.IsWorkingDayAsync(start.AddDays(1)) &&
              await service.IsNonWorkingDayAsync(start.AddDays(3)) &&
              !await service.IsWorkingDayAsync(start.AddDays(3)),
            "Calendar service checks consistently ignore zero flags and exclude weekends");
        check((await service.GetWorkingDaysAsync(start, end)).SequenceEqual([start.AddDays(1), end]),
            "Working-day service loads calendar exceptions for the date range");
        check(await service.GetWorkingHoursAsync(start, end) == 16 &&
              await service.CalculateManHoursAsync(start, end) == 16,
            "Date-to-hours calculations exclude holidays using configured working hours per day");
        check(await service.CalculateEndDateAsync(start, 16) == end &&
              await service.CalculateEndDateAsync(start.AddDays(2), 8) == end,
            "Hours-to-end-date scheduling skips a holiday start and weekends");
        check(await service.CalculateManHoursAsync(end.AddHours(23), end.AddHours(1)) == 8,
            "Same-day date-to-hours calculation includes one working day regardless of stored times");
        check(WBSProgressCalculator.IsOverdue(new()
        {
            TaskDetialId = 1, PlanManHour = 8, ActualManHour = 10
        }, start), "Holiday changes preserve the hours-only overdue rule without date requirements");
    }

    private sealed class CalendarRepository(List<WorkingCalendarDto> calendar) : IWorkingCalendarRepository
    {
        private List<WorkingCalendar> Entries(DateTime from, DateTime to) => calendar
            .Where(entry => entry.Date.Date >= from.Date && entry.Date.Date <= to.Date)
            .Select(entry => new WorkingCalendar { Date = entry.Date, IsNonWorkingDay = entry.IsNonWorkingDay }).ToList();
        public Task<WorkingCalendar?> GetByDateAsync(DateTime date) =>
            Task.FromResult(Entries(date, date).FirstOrDefault());
        public Task<List<WorkingCalendar>> GetByDateRangeAsync(DateTime start, DateTime end) =>
            Task.FromResult(Entries(start, end));
        public Task<bool> IsNonWorkingDayAsync(DateTime date) => Task.FromResult(
            date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || Entries(date, date).Any(entry => entry.IsNonWorkingDay));
        public Task<List<WorkingCalendar>> GetAllAsync() => Task.FromResult(Entries(DateTime.MinValue, DateTime.MaxValue));
    }

    private sealed class Settings : ISystemSettingService
    {
        public Task<string?> GetValueAsync(string key) => Task.FromResult<string?>("8");
        public Task<decimal> GetWorkingHoursPerDayAsync() => Task.FromResult(8m);
    }
}
