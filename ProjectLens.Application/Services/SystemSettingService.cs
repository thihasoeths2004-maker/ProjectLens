using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;

namespace ProjectLens.Application.Services
{
    public class SystemSettingService : ISystemSettingService
    {
        private readonly ISystemSettingRepository _repository;

        public SystemSettingService(
            ISystemSettingRepository repository)
        {
            _repository = repository;
        }

        public async Task<string?> GetValueAsync(
            string key)
        {
            return await _repository.GetValueAsync(key);
        }

        public async Task<decimal> GetWorkingHoursPerDayAsync()
        {
            var value =
                await GetValueAsync(
                    "WorkingHoursPerDay");

            if (decimal.TryParse(
                value,
                out var workingHours))
            {
                return workingHours;
            }

            // Fallback only if DB setting is missing
            return 7.5m;
        }
    }
}