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

        public ProjectPhaseCustomFieldService(
            IProjectPhaseCustomFieldRepository repository)
        {
            _repository = repository;
        }

        public async Task<List<ProjectPhaseCustomFieldDto>> GetByProjectPhaseIdAsync(int projectPhaseId)
        {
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

            entity.FieldName = dto.FieldName;
            entity.DataType = CustomFieldTypes.Normalize(dto.DataType);
            entity.IsRequired = dto.IsRequired;
            entity.ShowInGrid = dto.ShowInGrid;
            entity.DisplayOrder = dto.DisplayOrder;
            entity.Placeholder = dto.Placeholder;
            entity.Unit = dto.Unit;

            await _repository.UpdateAsync(entity);
        }

        public async Task DeleteAsync(int id)
        {
            await _repository.DeleteAsync(id);
        }

        public Task<CustomFieldDeletionInfoDto> GetDeletionInfoAsync(int id, int skip = 0)
            => _repository.GetDeletionInfoAsync(id, skip);
    }
}
