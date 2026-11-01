using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface ISystemSettingRepository
    {
        Task<SystemSetting?> GetByProjectIdAsync(int projectId);

        Task<int?> GetProjectTeamIdAsync(int projectId);

        Task SetValueAsync(int projectId, decimal value);
    }
}
