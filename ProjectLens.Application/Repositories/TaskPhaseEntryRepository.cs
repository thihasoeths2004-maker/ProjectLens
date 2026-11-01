using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Repositories;

namespace ProjectLens.Infrastructure.Repositories
{
    public class TaskPhaseEntryRepository : ITaskPhaseEntryRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;
        private readonly ITaskAuthorization _authorization;

        public TaskPhaseEntryRepository(
            IDbContextFactory<ApplicationDbContext> factory, ITaskAuthorization authorization)
        {
            _factory = factory;
            _authorization = authorization;
        }

        public async Task<TaskDetail> AddAsync(TaskDetail taskDetail)
        {
            if (taskDetail.Id != 0) throw new ArgumentException("A new task phase cannot have an existing identifier.", nameof(taskDetail));
            await TaskDetailMutationWriter.WriteAsync(_factory, _authorization, taskDetail);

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
