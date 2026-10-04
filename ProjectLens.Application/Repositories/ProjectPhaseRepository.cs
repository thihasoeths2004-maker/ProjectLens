using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Application.Repositories
{
    public class ProjectPhaseRepository : IProjectPhaseRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;

        public ProjectPhaseRepository(IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }

        public async Task AddAsync(ProjectPhase projectPhase)
        {
            await using var context = await _factory.CreateDbContextAsync();

            await context.ProjectPhases.AddAsync(projectPhase);

            await context.SaveChangesAsync();
        }

        public async Task<List<ProjectPhase>> GetByProjectIdAsync(int projectId)
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.ProjectPhases

                .Include(x => x.PhaseMaster)

                .Include(x => x.ProjectPhaseCustomFields)

                .Where(x => x.ProjectId == projectId)

                .ToListAsync();
        }

        public async Task DeleteAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            var phase = await context.ProjectPhases.FindAsync(id);

            if (phase != null)
            {
                context.ProjectPhases.Remove(phase);
                await context.SaveChangesAsync();
            }
        }

        public async Task<ProjectPhase?> GetByIdAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.ProjectPhases
                .Include(x => x.PhaseMaster)
                .Include(x => x.ProjectPhaseCustomFields)
                .FirstOrDefaultAsync(x => x.Id == id);
        }
    }
}