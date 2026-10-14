using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Services
{
    public class WBSService : IWBSService
    {
        private readonly IWBSRepository _wBSRepository;
        private readonly ITaskAuthorization _authorization;

        public WBSService(IWBSRepository repository, ITaskAuthorization authorization)
        {
            _wBSRepository = repository;
            _authorization = authorization;
        }
        public async Task<List<CodePhaseDTO>> GetAllCodePhaseTaskDetailsAsync(int projectId)
        {
            return await _wBSRepository.GetAllCodePhaseAsync(projectId);
        }

        public async Task<List<UTCreationPhaseDTO>> GetAllUTCreationPhaseTaskDetailsAsync(int projectId)
        {
            return await _wBSRepository.GetAllUTCreationPhaseAsync(projectId);
        }

        public async Task<List<WBSGridRowDTO>> GetAllWBSTaskDetialAsync(int projectId)
        {
            return await _wBSRepository.GetAllWBSTaskDetialAsync(projectId);
        }

        public async Task<WBSGridDataDTO> GetWBSGridDataAsync(int projectId)
        {
            return await _wBSRepository.GetWBSGridDataAsync(projectId);
        }

        public Task<List<WBSStaffOptionDTO>> GetWBSStaffOptionsAsync() => _wBSRepository.GetWBSStaffOptionsAsync();
        public async Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request)
        {
            await _authorization.EnsurePermissionAsync(request.ProjectId, "tasks.edit");
            if (request.Phases.Any(p => p.IsRemoved))
                await _authorization.EnsurePermissionAsync(request.ProjectId, "tasks.delete");
            return await _wBSRepository.UpdateWBSRowAsync(request);
        }
        public async Task<bool> RemoveWBSRowAsync(int projectId, int taskId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.delete");
            return await _wBSRepository.RemoveWBSRowAsync(projectId, taskId);
        }
        public async Task<WBSGridDataDTO> GetWBSExportDataAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.export");
            return await _wBSRepository.GetWBSGridDataAsync(projectId);
        }

        public async Task<int> GetDistinctTaskCountByProjectAsync(int projectId)
        {
            return await _wBSRepository.GetDistinctTaskCountByProjectAsync(projectId);
        }

        public async Task<List<WBSPhaseDTO>> GetWBSPhasesByProjectIDAsync(int projectId)
        {
            return await _wBSRepository.GetWBSPhasesByProjectIDAsync(projectId);
        }

        public async Task<List<WBSPhaseDTO>> GetAllWBSPhasesAsync()
        {
            return await _wBSRepository.GetAllWBSPhasesAsync();
        }

        public async Task<List<ProjectResponseDto>> GetActiveProjectsByTeamAsync(int teamId)
        {
            return await _wBSRepository.GetActiveProjectsByTeamAsync(teamId);
        }
    }
}
