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

        public WBSService(IWBSRepository repository)
        {
            _wBSRepository = repository;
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
        public Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request) => _wBSRepository.UpdateWBSRowAsync(request);
        public Task<bool> RemoveWBSRowAsync(int projectId, int taskId) => _wBSRepository.RemoveWBSRowAsync(projectId, taskId);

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
