using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface IWorkingCalendarService
    {
        Task<bool> IsWorkingDayAsync(
            DateTime date);

        Task<bool> IsNonWorkingDayAsync(
            DateTime date);


        Task<List<DateTime>> GetWorkingDaysAsync(
            DateTime startDate,
            DateTime endDate);


        Task<decimal> GetWorkingHoursAsync(
            DateTime startDate,
            DateTime endDate, int projectId);


        Task<DateTime> CalculateEndDateAsync(
            DateTime startDate,
            decimal manHours, int projectId);


        Task<decimal> CalculateManHoursAsync(
            DateTime startDate,
            DateTime endDate, int projectId);


        Task<List<WorkingCalendarDto>> GetCalendarExceptionsAsync(
            DateTime startDate,
            DateTime endDate);
    }
}
