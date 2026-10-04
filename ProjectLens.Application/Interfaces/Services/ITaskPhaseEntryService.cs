using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface ITaskPhaseEntryService
    {
        Task<int> CreateAsync(TaskCreateDto dto);

        Task<TaskDetailSaveDto?> GetByIdAsync(int id);

        Task<IEnumerable<TaskDetailSaveDto>> GetAllAsync();
    }
}