using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Services
{
    public class ProjectPhaseService : IProjectPhaseService
    {
        private readonly IProjectPhaseRepository _repository;

        public ProjectPhaseService(
            IProjectPhaseRepository repository)
        {
            _repository = repository;
        }


        public async Task<List<ProjectPhaseDto>> GetByProjectIdAsync(int projectId)
        {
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

        public async Task<ProjectPhaseDto?> GetByIdAsync(int id)
        {
            var phase = await _repository.GetByIdAsync(id);

            if (phase == null)
                return null;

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
