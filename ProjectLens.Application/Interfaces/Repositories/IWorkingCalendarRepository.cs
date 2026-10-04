using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IWorkingCalendarRepository
    {
        Task<WorkingCalendar?> GetByDateAsync(DateTime date);

        Task<List<WorkingCalendar>> GetByDateRangeAsync(
            DateTime startDate,
            DateTime endDate);

        Task<bool> IsNonWorkingDayAsync(DateTime date);

        Task<List<WorkingCalendar>> GetAllAsync();
    }
}