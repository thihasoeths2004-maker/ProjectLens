using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Services
{
    public class ProjectPhaseCustomFieldService : IProjectPhaseCustomFieldService
    {
        private readonly IProjectPhaseCustomFieldRepository _repository;
        private readonly IProjectPhaseRepository _phases;
        private readonly IProjectAuthorization _authorization;

        public ProjectPhaseCustomFieldService(
            IProjectPhaseCustomFieldRepository repository, IProjectPhaseRepository phases, IProjectAuthorization authorization)
        {
            _repository = repository;
            _phases = phases;
            _authorization = authorization;
        }

        public async Task<List<ProjectPhaseCustomFieldDto>> GetByProjectPhaseIdAsync(int projectPhaseId)
        {
            await EnsurePhaseAccessAsync(projectPhaseId, false);
            var fields = await _repository.GetByProjectPhaseIdAsync(projectPhaseId);

            return fields.Select(x => new ProjectPhaseCustomFieldDto
            {
                Id = x.Id,
                ProjectPhaseId = x.ProjectPhaseId,
                FieldName = x.FieldName,
                DataType = CustomFieldTypes.Normalize(x.DataType),
                IsRequired = x.IsRequired,
                ShowInGrid = x.ShowInGrid,
                DisplayOrder = x.DisplayOrder,
                Placeholder = x.Placeholder,
                Unit = x.Unit
            }).ToList();
        }

        public async Task<ProjectPhaseCustomFieldDto?> GetByIdAsync(int id)
        {
            var field = await _repository.GetByIdAsync(id);

            if (field == null)
                return null;
            await EnsurePhaseAccessAsync(field.ProjectPhaseId, false);

            return new ProjectPhaseCustomFieldDto
            {
                Id = field.Id,
                ProjectPhaseId = field.ProjectPhaseId,
                FieldName = field.FieldName,
                DataType = CustomFieldTypes.Normalize(field.DataType),
                IsRequired = field.IsRequired,
                ShowInGrid = field.ShowInGrid,
                DisplayOrder = field.DisplayOrder,
                Placeholder = field.Placeholder,
                Unit = field.Unit
            };
        }

        public async Task CreateAsync(ProjectPhaseCustomFieldSaveDto dto)
        {
            await EnsurePhaseAccessAsync(dto.ProjectPhaseId, true);
            if (!CustomFieldTypes.IsSupported(dto.DataType))
                throw new InvalidOperationException("Select Text, Number, Date, or Boolean for the custom field type.");
            var entity = new ProjectPhaseCustomField
            {
                ProjectPhaseId = dto.ProjectPhaseId,
                FieldName = dto.FieldName,
                DataType = CustomFieldTypes.Normalize(dto.DataType),
                IsRequired = dto.IsRequired,
                ShowInGrid = dto.ShowInGrid,
                DisplayOrder = dto.DisplayOrder,
                Placeholder = dto.Placeholder,
                Unit = dto.Unit
            };

            await _repository.AddAsync(entity);
        }

        public async Task UpdateAsync(ProjectPhaseCustomFieldSaveDto dto)
        {
            if (!CustomFieldTypes.IsSupported(dto.DataType))
                throw new InvalidOperationException("Select Text, Number, Date, or Boolean for the custom field type.");
            var entity = await _repository.GetByIdAsync(dto.Id);

            if (entity is null)
                throw new KeyNotFoundException(
                    $"Custom field with ID {dto.Id} was not found.");
            if (entity.ProjectPhaseId != dto.ProjectPhaseId)
                throw new UnauthorizedAccessException("The phase of a custom field cannot be changed.");
            await EnsurePhaseAccessAsync(entity.ProjectPhaseId, true);

            entity.FieldName = dto.FieldName;
            entity.DataType = CustomFieldTypes.Normalize(dto.DataType);
            entity.IsRequired = dto.IsRequired;
            entity.ShowInGrid = dto.ShowInGrid;
            entity.DisplayOrder = dto.DisplayOrder;
            entity.Placeholder = dto.Placeholder;
            entity.Unit = dto.Unit;

            await _repository.UpdateAsync(entity);
        }

        public async Task UpdateOrderAsync(int projectPhaseId, IReadOnlyList<int> orderedIds)
        {
            await EnsurePhaseAccessAsync(projectPhaseId, true);
            await _repository.UpdateOrderAsync(projectPhaseId, orderedIds);
        }

        public async Task DeleteAsync(int id)
        {
            var entity = await _repository.GetByIdAsync(id) ?? throw new KeyNotFoundException("The custom field no longer exists.");
            await EnsurePhaseAccessAsync(entity.ProjectPhaseId, true);
            await _repository.DeleteAsync(id);
        }

        public Task<CustomFieldDeletionInfoDto> GetDeletionInfoAsync(int id, int skip = 0)
            => _repository.GetDeletionInfoAsync(id, skip);
        private async Task EnsurePhaseAccessAsync(int phaseId, bool manage)
        {
            var phase = await _phases.GetByIdAsync(phaseId) ?? throw new KeyNotFoundException("The project phase no longer exists.");
            if (manage)
            {
                await _authorization.EnsureAsync(phase.ProjectId, "projects.edit");
                await _authorization.EnsureAsync(phase.ProjectId, ProjectDetailPermissions.Phases);
            }
            else await _authorization.EnsureReadAsync(phase.ProjectId);
        }
    }
}
