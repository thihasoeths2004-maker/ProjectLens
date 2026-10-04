using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface ISystemSettingRepository
    {
        Task<SystemSetting?> GetByKeyAsync(string key);

        Task<string?> GetValueAsync(string key);
    }
}