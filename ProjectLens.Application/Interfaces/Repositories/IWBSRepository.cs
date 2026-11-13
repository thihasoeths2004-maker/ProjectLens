using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IWBSRepository
    {
        Task<List<ProjectResponseDto>> GetProjectsAsync(ProjectLens.Shared.Services.TaskProjectLifecycleView view, int? teamId) =>
            view == ProjectLens.Shared.Services.TaskProjectLifecycleView.Active
                ? teamId.HasValue ? GetActiveProjectsByTeamAsync(teamId.Value) : GetActiveProjectsAsync()
                : Task.FromResult(new List<ProjectResponseDto>());
        async Task<ProjectResponseDto?> GetProjectAsync(int id) => (await GetActiveProjectsAsync()).SingleOrDefault(p => p.Id == id);
        Task<List<ProjectResponseDto>> GetActiveProjectsAsync();
        Task<List<CodePhaseDTO>> GetAllCodePhaseAsync(int projectId);

        Task<List<UTCreationPhaseDTO>> GetAllUTCreationPhaseAsync(int projectId);

        Task<List<WBSGridRowDTO>> GetAllWBSTaskDetialAsync(int projectId);

        Task<WBSGridDataDTO> GetWBSGridDataAsync(int projectId);

        Task<List<WBSStaffOptionDTO>> GetWBSStaffOptionsAsync(int projectId);
        Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request);
        Task<bool> RemoveWBSRowAsync(int projectId, int taskId);

        Task<int> GetDistinctTaskCountByProjectAsync(int projectId);

        Task<List<WBSPhaseDTO>> GetWBSPhasesByProjectIDAsync(int projectId);

        Task<List<WBSPhaseDTO>> GetAllWBSPhasesAsync();

        Task<List<ProjectResponseDto>> GetActiveProjectsByTeamAsync(int teamId);
    }
}
