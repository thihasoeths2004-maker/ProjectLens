using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Services;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Repositories
{
    public class ProjectPhaseCustomFieldRepository : IProjectPhaseCustomFieldRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;
        private readonly ICurrentUserService _currentUser;
        private readonly IPermissionService _permissions;

        public ProjectPhaseCustomFieldRepository(
            IDbContextFactory<ApplicationDbContext> factory,
            ICurrentUserService currentUser, IPermissionService permissions)
        {
            _factory = factory;
            _currentUser = currentUser;
            _permissions = permissions;
        }

        public async Task<List<ProjectPhaseCustomField>> GetByProjectPhaseIdAsync(int projectPhaseId)
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.ProjectPhaseCustomFields
                .Where(x => x.ProjectPhaseId == projectPhaseId)
                .OrderBy(x => x.DisplayOrder)
                .ThenBy(x => x.Id)
                .ToListAsync();
        }

        public async Task<ProjectPhaseCustomField?> GetByIdAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.ProjectPhaseCustomFields
                .FirstOrDefaultAsync(x => x.Id == id);
        }

        public async Task AddAsync(ProjectPhaseCustomField entity)
        {
            await using var context = await _factory.CreateDbContextAsync();

            await context.ProjectPhaseCustomFields.AddAsync(entity);

            await context.SaveChangesAsync();
        }

        public async Task UpdateAsync(ProjectPhaseCustomField entity)
        {
            await using var context = await _factory.CreateDbContextAsync();

            context.ProjectPhaseCustomFields.Update(entity);

            await context.SaveChangesAsync();
        }

        public async Task UpdateOrderAsync(int projectPhaseId, IReadOnlyList<int> orderedIds)
        {
            var ids = orderedIds.ToArray();
            if (ids.Distinct().Count() != ids.Length)
                throw new ArgumentException("Each custom field must appear once in the order.");
            await using var coordinator = await _factory.CreateDbContextAsync();
            await coordinator.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var db = await _factory.CreateDbContextAsync();
                await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var projectId = await db.ProjectPhases.Where(p => p.Id == projectPhaseId)
                    .Select(p => (int?)p.ProjectId).SingleOrDefaultAsync()
                    ?? throw new InvalidOperationException("The project phase no longer exists. Refresh the configuration.");
                await AuthorizeDeletionAsync(projectId);
                var fields = await db.ProjectPhaseCustomFields.Where(f => f.ProjectPhaseId == projectPhaseId).ToListAsync();
                if (fields.Count != ids.Length || !fields.Select(f => f.Id).ToHashSet().SetEquals(ids))
                    throw new InvalidOperationException("The custom fields have changed. Refresh the configuration before reordering.");
                var positions = ids.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index + 1);
                foreach (var field in fields) field.DisplayOrder = positions[field.Id];
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        }

        public async Task DeleteAsync(int id)
        {
            await using var strategyContext = await _factory.CreateDbContextAsync();
            await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = await _factory.CreateDbContextAsync();
                await using var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var entity = await context.ProjectPhaseCustomFields
                    .Include(x => x.ProjectPhase).ThenInclude(x => x.Project)
                    .SingleOrDefaultAsync(x => x.Id == id)
                    ?? throw new InvalidOperationException("This column no longer exists. Refresh the configuration.");
                await AuthorizeDeletionAsync(entity.ProjectPhase.ProjectId);
                // Protect every stored row, including blank, zero and false values.
                // The serializable range lock prevents a new value arriving between this check and deletion.
                if (await context.TaskCustomValues.AnyAsync(x => x.CustomFieldId == id))
                    throw new InvalidOperationException("This column is used by tasks and cannot be deleted. Refresh the usage list to see which tasks use it.");
                context.ProjectPhaseCustomFields.Remove(entity);
                // Existing interceptor records the deletion and its actor in project history.
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        }

        private async Task<int> AuthorizeDeletionAsync(int projectId)
        {
            var actor = await _currentUser.GetUserIdAsync();
            if (actor is not > 0 || !await _currentUser.IsAuthenticatedAsync() ||
                !await _permissions.HasProjectPermissionAsync(actor.Value, "projects.edit", projectId) ||
                !await _permissions.HasProjectPermissionAsync(actor.Value, ProjectDetailPermissions.Phases, projectId))
                throw new UnauthorizedAccessException("Phases and Edit permissions are required for this project.");
            return actor.Value;
        }

        public async Task<CustomFieldDeletionInfoDto> GetDeletionInfoAsync(int id, int skip = 0)
        {
            await using var context = await _factory.CreateDbContextAsync();
            var field = await context.ProjectPhaseCustomFields.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.FieldName, x.ProjectPhase.ProjectId, x.ProjectPhase.Project.TeamId,
                    PhaseName = x.ProjectPhase.PhaseMaster.Name }).SingleOrDefaultAsync()
                ?? throw new InvalidOperationException("This column no longer exists. Refresh the configuration.");
            var actor = await AuthorizeDeletionAsync(field.ProjectId);
            var canViewTasks = await _permissions.HasProjectPermissionAsync(actor, "tasks.view", field.ProjectId);
            var usedTasks = context.Tasks.AsNoTracking()
                .Where(t => context.TaskCustomValues.Any(v => v.CustomFieldId == id && v.TaskId == t.Id));
            var count = await usedTasks.CountAsync();
            var offset = Math.Clamp(skip, 0, count == 0 ? 0 : (count - 1) / 10 * 10);
            var tasks = canViewTasks ? await usedTasks.OrderBy(t => t.Name).ThenBy(t => t.Id)
                .Skip(offset).Take(10).Select(t => new CustomFieldTaskUsageDto(t.Id, t.Name)).ToListAsync() : [];
            return new(id, field.FieldName, field.ProjectId, field.PhaseName, count, offset, canViewTasks, tasks);
        }
    }
}
