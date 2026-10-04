using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Repositories
{
    public class ProjectPhaseCustomFieldRepository : IProjectPhaseCustomFieldRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;

        public ProjectPhaseCustomFieldRepository(
            IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }

        public async Task<List<ProjectPhaseCustomField>> GetByProjectPhaseIdAsync(int projectPhaseId)
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.ProjectPhaseCustomFields
                .Where(x => x.ProjectPhaseId == projectPhaseId)
                .OrderBy(x => x.DisplayOrder)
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

        public async Task DeleteAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            var entity = await context.ProjectPhaseCustomFields.FindAsync(id);

            if (entity == null)
                return;

            context.ProjectPhaseCustomFields.Remove(entity);

            await context.SaveChangesAsync();
        }
    }
}
