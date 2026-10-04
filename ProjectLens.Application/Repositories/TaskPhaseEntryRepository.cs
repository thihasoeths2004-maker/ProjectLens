using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Infrastructure.Repositories
{
    public class TaskPhaseEntryRepository : ITaskPhaseEntryRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;

        public TaskPhaseEntryRepository(
            IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }

        public async Task<TaskDetail> AddAsync(TaskDetail taskDetail)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            context.TaskDetails.Add(taskDetail);

            await context.SaveChangesAsync();

            return taskDetail;
        }

        public async Task<TaskDetail?> GetByIdAsync(int id)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            return await context.TaskDetails
                .Include(x => x.ProjectPhase)
                .Include(x => x.Staff)
                .Include(x => x.Task)
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id);
        }

        public async Task<IEnumerable<TaskDetail>> GetAllAsync()
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            return await context.TaskDetails
                .Include(x => x.ProjectPhase)
                .Include(x => x.Staff)
                .Include(x => x.Task)
                .AsNoTracking()
                .OrderBy(x => x.Id)
                .ToListAsync();
        }
    }
}