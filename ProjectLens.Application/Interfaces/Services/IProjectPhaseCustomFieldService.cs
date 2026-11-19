using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface IProjectPhaseCustomFieldService
    {
        Task<List<ProjectPhaseCustomFieldDto>> GetByProjectPhaseIdAsync(int projectPhaseId);

        Task<ProjectPhaseCustomFieldDto?> GetByIdAsync(int id);

        Task CreateAsync(ProjectPhaseCustomFieldSaveDto dto);

        Task UpdateAsync(ProjectPhaseCustomFieldSaveDto dto);
        Task UpdateOrderAsync(int projectPhaseId, IReadOnlyList<int> orderedIds);

        Task DeleteAsync(int id);
        Task<CustomFieldDeletionInfoDto> GetDeletionInfoAsync(int id, int skip = 0);
    }
}
