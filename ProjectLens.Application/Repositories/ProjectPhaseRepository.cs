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
                // Keep dependency checks and deletion in the same transaction.
                var reason = await GetDeletionBlockReasonAsync(context, id);
                if (reason is not null)
                    throw new ArgumentException(reason);
                context.ProjectPhases.Remove(phase);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        }

        public async Task<string?> GetDeletionBlockReasonAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();
            return await GetDeletionBlockReasonAsync(context, id);
        }

        internal static async Task<string?> GetDeletionBlockReasonAsync(ApplicationDbContext context, int id)
        {
            var usage = await context.ProjectPhases.Where(p => p.Id == id).Select(p => new
            {
                HasTasks = context.TaskDetails.Any(t => t.ProjectPhaseId == p.Id) ||
                    context.TaskCustomValues.Any(v => v.CustomField.ProjectPhaseId == p.Id),
                HasReviewMapping = context.ExternalReviewPhaseMappings.Any(m => m.ProjectPhaseId == p.Id)
            }).SingleOrDefaultAsync() ?? throw new InvalidOperationException("This phase no longer exists. Refresh the phases.");

            if (usage.HasTasks)
                return "This phase cannot be deleted because it is used by tasks.";
            if (usage.HasReviewMapping)
                return "Remove this phase's mapping in External Review setup before deleting the phase.";
            return null;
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
