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
            await using var strategyContext = await _factory.CreateDbContextAsync();
            await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = await _factory.CreateDbContextAsync();
                await using var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var phase = await context.ProjectPhases.FindAsync(id)
                    ?? throw new InvalidOperationException("This phase no longer exists. Refresh the phases.");
                // Keep the usage check and deletion in one transaction, including concurrent task creation.
                if (await UsedByTasks(context, id).AnyAsync())
                    throw new ArgumentException("This phase cannot be deleted because it is used by tasks.");
                context.ProjectPhases.Remove(phase);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        }

        public async Task<bool> HasTasksAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();
            return await UsedByTasks(context, id).AnyAsync();
        }

        private static IQueryable<ProjectPhase> UsedByTasks(ApplicationDbContext context, int id) =>
            context.ProjectPhases.Where(p => p.Id == id &&
                (context.TaskDetails.Any(t => t.ProjectPhaseId == p.Id) ||
                 context.TaskCustomValues.Any(v => v.CustomField.ProjectPhaseId == p.Id)));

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
