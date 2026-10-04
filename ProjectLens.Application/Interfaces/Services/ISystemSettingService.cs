namespace ProjectLens.Application.Interfaces.Services
{
    public interface ISystemSettingService
    {
        Task<string?> GetValueAsync(string key);

        Task<decimal> GetWorkingHoursPerDayAsync();
    }
}