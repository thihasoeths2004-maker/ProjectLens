using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IProjectPhaseCustomFieldRepository
    {
        Task<List<ProjectPhaseCustomField>> GetByProjectPhaseIdAsync(int projectPhaseId);

        Task<ProjectPhaseCustomField?> GetByIdAsync(int id);

        Task AddAsync(ProjectPhaseCustomField entity);

        Task UpdateAsync(ProjectPhaseCustomField entity);
        Task UpdateOrderAsync(int projectPhaseId, IReadOnlyList<int> orderedIds);

        Task DeleteAsync(int id);
        Task<ProjectLens.Shared.DTOs.CustomFieldDeletionInfoDto> GetDeletionInfoAsync(int id, int skip = 0);
    }
}
