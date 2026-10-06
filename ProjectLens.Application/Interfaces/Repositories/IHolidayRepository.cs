using ProjectLens.Shared.DTOs;
namespace ProjectLens.Application.Interfaces.Repositories;

public interface IHolidayRepository
{
    Task<List<HolidayEntry>> GetHolidaysAsync();
    Task<List<HolidayEntry>> GetHolidaysForDatesAsync(IEnumerable<DateTime> dates);
    Task<HolidayEntry> SaveHolidayAsync(HolidayValues values, HolidayEntry? original);
    Task DeleteHolidayAsync(HolidayEntry original);
    Task<HolidayImportResult> ImportHolidaysAsync(HolidayImportPreview preview);
}
