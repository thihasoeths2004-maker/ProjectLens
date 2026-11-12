using ProjectLens.Domain.Entities;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IProjectPhaseRepository
    {
        Task AddAsync(ProjectPhase projectPhase);

        Task<List<ProjectPhase>> GetByProjectIdAsync(int projectId);

        Task DeleteAsync(int id);

        Task<bool> HasTasksAsync(int id);

        Task<ProjectPhase?> GetByIdAsync(int id);
    }
}
