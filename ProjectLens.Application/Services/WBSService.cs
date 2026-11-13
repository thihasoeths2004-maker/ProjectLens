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
        private readonly IProjectAuthorization _projects;

        public WBSService(IWBSRepository repository, ITaskAuthorization authorization, IProjectAuthorization projects)
        {
            _wBSRepository = repository;
            _authorization = authorization;
            _projects = projects;
        }
        public async Task<List<ProjectResponseDto>> GetAccessibleActiveProjectsAsync()
            => await GetAccessibleProjectsAsync(ProjectLens.Shared.Services.TaskProjectLifecycleView.Active);

        public async Task<ProjectResponseDto?> GetAccessibleProjectAsync(int id)
        {
            await _authorization.EnsurePermissionAsync(id, "tasks.view");
            return await _wBSRepository.GetProjectAsync(id);
        }

        public async Task<List<ProjectResponseDto>> GetAccessibleProjectsAsync(ProjectLens.Shared.Services.TaskProjectLifecycleView view)
        {
            if (!Enum.IsDefined(view)) throw new ArgumentOutOfRangeException(nameof(view));
            var teamId = await _authorization.GetProjectSelectionTeamAsync();
            var projects = await _wBSRepository.GetProjectsAsync(view, teamId);
            var allowedIds = (await _projects.GetAccessibleIdsAsync("tasks.view", teamId)).ToHashSet();
            return projects.Where(x => allowedIds.Contains(x.Id)).ToList();
        }
        public async Task<List<CodePhaseDTO>> GetAllCodePhaseTaskDetailsAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            return await _wBSRepository.GetAllCodePhaseAsync(projectId);
        }

        public async Task<List<UTCreationPhaseDTO>> GetAllUTCreationPhaseTaskDetailsAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            return await _wBSRepository.GetAllUTCreationPhaseAsync(projectId);
        }

        public async Task<List<WBSGridRowDTO>> GetAllWBSTaskDetialAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            return await _wBSRepository.GetAllWBSTaskDetialAsync(projectId);
        }

        public async Task<WBSGridDataDTO> GetWBSGridDataAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            var data = await _wBSRepository.GetWBSGridDataAsync(projectId);
            var scope = await _authorization.GetMutationScopeAsync(projectId);
            foreach (var row in data.Rows)
                row.Access = scope.ForRow(row.Phases.Where(p => p.HasTaskDetail && p.ProjectPhaseId.HasValue)
                    .Select(p => (p.ProjectPhaseId!.Value, p.AssigneeId)), row.HasUnassignedCustomValues);
            return data;
        }

        public async Task<List<WBSStaffOptionDTO>> GetWBSStaffOptionsAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.edit");
            return await _wBSRepository.GetWBSStaffOptionsAsync(projectId);
        }
        public async Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request)
        {
            if (request.Phases.Count == 0 || request.Phases.Any(phase => !phase.IsRemoved))
                await _authorization.EnsurePermissionAsync(request.ProjectId, "tasks.edit");
            if (request.Phases.Any(phase => phase.IsRemoved))
                await _authorization.EnsurePermissionAsync(request.ProjectId, "tasks.delete");
            return await _wBSRepository.UpdateWBSRowAsync(request);
        }

        public async Task<bool> RemoveWBSRowAsync(int projectId, int taskId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.delete");
            return await _wBSRepository.RemoveWBSRowAsync(projectId, taskId);
        }

        public async Task<int> GetDistinctTaskCountByProjectAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            return await _wBSRepository.GetDistinctTaskCountByProjectAsync(projectId);
        }

        public async Task<List<WBSPhaseDTO>> GetWBSPhasesByProjectIDAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            return await _wBSRepository.GetWBSPhasesByProjectIDAsync(projectId);
        }

        public async Task<List<WBSPhaseDTO>> GetAllWBSPhasesAsync()
        {
            return await _wBSRepository.GetAllWBSPhasesAsync();
        }

        public async Task<List<ProjectResponseDto>> GetActiveProjectsByTeamAsync(int teamId)
        {
            await _authorization.EnsureTeamPermissionAsync(teamId, "tasks.view");
            var allowedIds = (await _projects.GetAccessibleIdsAsync("tasks.view", teamId)).ToHashSet();
            return (await _wBSRepository.GetActiveProjectsByTeamAsync(teamId)).Where(x => allowedIds.Contains(x.Id)).ToList();
        }
    }
}
