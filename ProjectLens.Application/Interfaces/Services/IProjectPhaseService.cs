using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface IProjectPhaseService
    {
        Task<List<ProjectPhaseDto>> GetByProjectIdAsync(int projectId);

        Task<ProjectPhaseDto?> GetByIdAsync(int id);

        Task<string?> GetDeletionBlockReasonAsync(int id);

        Task DeleteAsync(int id);
    }
}
