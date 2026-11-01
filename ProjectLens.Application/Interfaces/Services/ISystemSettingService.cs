namespace ProjectLens.Application.Interfaces.Services
{
    public interface ISystemSettingService
    {
        Task<decimal> GetWorkingHoursPerDayAsync(int projectId);

        Task<bool> CanEditAsync(int projectId);

        Task SetWorkingHoursPerDayAsync(int projectId, decimal value);
    }
}
