using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface IWBSService
    {
        Task<List<ProjectResponseDto>> GetAccessibleProjectsAsync(ProjectLens.Shared.Services.TaskProjectLifecycleView view) =>
            view == ProjectLens.Shared.Services.TaskProjectLifecycleView.Active ? GetAccessibleActiveProjectsAsync() : Task.FromResult(new List<ProjectResponseDto>());
        async Task<ProjectResponseDto?> GetAccessibleProjectAsync(int id) => (await GetAccessibleActiveProjectsAsync()).SingleOrDefault(p => p.Id == id);
        Task<List<ProjectResponseDto>> GetAccessibleActiveProjectsAsync();
        Task<List<CodePhaseDTO>> GetAllCodePhaseTaskDetailsAsync(int projectId);

        Task<List<UTCreationPhaseDTO>> GetAllUTCreationPhaseTaskDetailsAsync(int projectId);

        Task<List<WBSGridRowDTO>> GetAllWBSTaskDetialAsync(int projectId);

        Task<WBSGridDataDTO> GetWBSGridDataAsync(int projectId);
        //Task<WBSGridDataDTO> GetWBSExportDataAsync(int projectId);

        Task<List<WBSStaffOptionDTO>> GetWBSStaffOptionsAsync(int projectId);
        Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request);
        Task<bool> RemoveWBSRowAsync(int projectId, int taskId);

        Task<int> GetDistinctTaskCountByProjectAsync(int projectId);

        Task<List<WBSPhaseDTO>> GetWBSPhasesByProjectIDAsync(int projectId);

        Task<List<WBSPhaseDTO>> GetAllWBSPhasesAsync();

        Task<List<ProjectResponseDto>> GetActiveProjectsByTeamAsync(int teamId);
    }
}
