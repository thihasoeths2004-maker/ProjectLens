using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services
{
    public class WorkingCalendarService : IWorkingCalendarService
    {
        private readonly IWorkingCalendarRepository _repository;
        private readonly ISystemSettingService _systemSettingService;

        public WorkingCalendarService(
            IWorkingCalendarRepository repository,
            ISystemSettingService systemSettingService)
        {
            _repository = repository;
            _systemSettingService = systemSettingService;
        }

        public async Task<bool> IsNonWorkingDayAsync(DateTime date)
        {
            var calendarEntry = await _repository.GetByDateAsync(date);

            // Explicit calendar setting has priority.
            if (calendarEntry != null)
            {
                return calendarEntry.IsNonWorkingDay;
            }

            // Default weekends are non-working days.
            return date.DayOfWeek == DayOfWeek.Saturday ||
                   date.DayOfWeek == DayOfWeek.Sunday;
        }

        public async Task<bool> IsWorkingDayAsync(
            DateTime date)
        {
            // Saturday
            if (date.DayOfWeek == DayOfWeek.Saturday)
                return false;

            // Sunday
            if (date.DayOfWeek == DayOfWeek.Sunday)
                return false;

            // Holiday / exception
            if (await IsNonWorkingDayAsync(date))
                return false;

            return true;
        }

        public async Task<List<DateTime>> GetWorkingDaysAsync(
            DateTime startDate,
            DateTime endDate)
        {
            var result = new List<DateTime>();

            if (endDate < startDate)
                return result;

            var exceptions =
                await _repository.GetByDateRangeAsync(
                    startDate,
                    endDate);

            var exceptionDates =
                exceptions
                    .Where(x => x.IsNonWorkingDay)
                    .Select(x => x.Date.Date)
                    .ToHashSet();

            for (
                var date = startDate.Date;
                date <= endDate.Date;
                date = date.AddDays(1))
            {
                // Saturday
                if (date.DayOfWeek == DayOfWeek.Saturday)
                    continue;

                // Sunday
                if (date.DayOfWeek == DayOfWeek.Sunday)
                    continue;

                // Holiday / exception
                if (exceptionDates.Contains(date))
                    continue;

                result.Add(date);
            }

            return result;
        }

        public async Task<decimal> GetWorkingHoursAsync(
            DateTime startDate,
            DateTime endDate)
        {
            if (endDate < startDate)
                return 0;

            var workingHoursPerDay =
                await GetWorkingHoursPerDayAsync();

            var workingDays =
                await GetWorkingDaysAsync(
                    startDate,
                    endDate);

            return workingDays.Count * workingHoursPerDay;
        }

        public async Task<DateTime> CalculateEndDateAsync(
            DateTime startDate,
            decimal manHours)
        {
            if (manHours <= 0)
                return startDate.Date;

            var workingHoursPerDay =
                await GetWorkingHoursPerDayAsync();

            if (workingHoursPerDay <= 0)
            {
                throw new InvalidOperationException(
                    "Working hours per day must be greater than zero.");
            }

            var remainingHours = manHours;

            var currentDate = startDate.Date;

            while (true)
            {
                if (await IsWorkingDayAsync(currentDate))
                {
                    remainingHours -= workingHoursPerDay;

                    if (remainingHours <= 0)
                    {
                        return currentDate;
                    }
                }

                currentDate = currentDate.AddDays(1);
            }
        }

        public async Task<decimal> CalculateManHoursAsync(
            DateTime startDate,
            DateTime endDate)
        {
            if (endDate < startDate)
            {
                throw new ArgumentException(
                    "End date cannot be before start date.");
            }

            var workingHoursPerDay =
                await GetWorkingHoursPerDayAsync();

            if (workingHoursPerDay <= 0)
            {
                throw new InvalidOperationException(
                    "Working hours per day must be greater than zero.");
            }

            var workingDays =
                await GetWorkingDaysAsync(
                    startDate,
                    endDate);

            return workingDays.Count * workingHoursPerDay;
        }

        private async Task<decimal> GetWorkingHoursPerDayAsync()
        {
            var value =
                await _systemSettingService.GetValueAsync(
                    "WorkingHoursPerDay");

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException(
                    "WorkingHoursPerDay is not configured in SystemSettings.");
            }

            if (!decimal.TryParse(
                    value,
                    out var hours))
            {
                throw new InvalidOperationException(
                    $"Invalid WorkingHoursPerDay value: {value}");
            }

            return hours;
        }

        public async Task<List<WorkingCalendarDto>>
           GetCalendarExceptionsAsync(
               DateTime startDate,
               DateTime endDate)
        {
            var exceptions =
                await _repository.GetByDateRangeAsync(
                    startDate,
                    endDate);

            return exceptions
                .Select(x => new WorkingCalendarDto
                {
                    Date = x.Date,
                    Name = x.Name,
                    IsNonWorkingDay = x.IsNonWorkingDay,
                    Description = x.Description
                })
                .ToList();
        }
    }
}