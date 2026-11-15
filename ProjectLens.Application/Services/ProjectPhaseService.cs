using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Services
{
    public class ProjectPhaseService : IProjectPhaseService
    {
        private readonly IProjectPhaseRepository _repository;
        private readonly IProjectAuthorization _authorization;

        public ProjectPhaseService(
            IProjectPhaseRepository repository, IProjectAuthorization authorization)
        {
            _repository = repository;
            _authorization = authorization;
        }


        public async Task<List<ProjectPhaseDto>> GetByProjectIdAsync(int projectId)
        {
            await _authorization.EnsureReadAsync(projectId);
            var phases = await _repository.GetByProjectIdAsync(projectId);


            return phases.Select(x => new ProjectPhaseDto
            {
                Id = x.Id,

                Name = x.PhaseMaster != null
                    ? x.PhaseMaster.Name
                    : "Unknown Phase",

                CustomFieldCount =
                    x.ProjectPhaseCustomFields?.Count ?? 0

            }).ToList();
        }

        public async Task<string?> GetDeletionBlockReasonAsync(int id)
        {
            var phase = await _repository.GetByIdAsync(id)
                ?? throw new InvalidOperationException("This phase no longer exists. Refresh the phases.");
            await _authorization.EnsureAsync(phase.ProjectId, "projects.edit");
            await _authorization.EnsureAsync(phase.ProjectId, ProjectDetailPermissions.Phases);
            return await _repository.GetDeletionBlockReasonAsync(id);
        }

        public async Task DeleteAsync(int id)
        {
            var phase = await _repository.GetByIdAsync(id)
                ?? throw new InvalidOperationException("This phase no longer exists. Refresh the phases.");
            await _authorization.EnsureAsync(phase.ProjectId, "projects.edit");
            await _authorization.EnsureAsync(phase.ProjectId, ProjectDetailPermissions.Phases);
            await _repository.DeleteAsync(id);
        }

        public async Task<ProjectPhaseDto?> GetByIdAsync(int id)
        {
            var phase = await _repository.GetByIdAsync(id);

            if (phase == null)
                return null;
            await _authorization.EnsureReadAsync(phase.ProjectId);

            return new ProjectPhaseDto
            {
                Id = phase.Id,
                Name = phase.PhaseMaster.Name,
                ProjectId = phase.ProjectId,
                CustomFieldCount = phase.ProjectPhaseCustomFields.Count
            };
        }
    }
}
