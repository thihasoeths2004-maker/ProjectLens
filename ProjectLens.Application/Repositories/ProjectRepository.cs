using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Internal;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Validation;

namespace ProjectLens.Application.Repositories
{
    public class ProjectRepository : IProjectRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;

        public ProjectRepository(IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }

        public async Task<IEnumerable<Project>> GetAllAsync()
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.Projects
                .Include(p => p.Team)
                .Include(p => p.Members)
                .Include(p => p.Phases)
                .AsSplitQuery()
                .AsNoTracking()
                .ToListAsync();
        }

        public async Task<Project?> GetByIdAsync(int id)
        {
            using var context = _factory.CreateDbContext();

            return await context.Projects
                .Include(p => p.Team)
                .Include(p => p.Members)
                .Include(p => p.Phases)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id);
        }


        public async Task AddAsync(Project project)
        {
            await SaveWithUniqueNameAsync(project, create: true);
        }


        public async Task UpdateAsync(Project project)
        {
            await SaveWithUniqueNameAsync(project, create: false);
        }

        private async Task SaveWithUniqueNameAsync(Project project, bool create)
        {
            await using var strategyContext = await _factory.CreateDbContextAsync();
            await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = await _factory.CreateDbContextAsync();
                await using var transaction = await context.Database.BeginTransactionAsync();
                project.Name = await ProjectNameGuard.EnsureAvailableAsync(context,
                    project.TeamId, project.Name, create ? null : project.Id);
                if (create)
                    await context.Projects.AddAsync(project);
                else
                {
                    var originalTeamId = await context.Projects.AsNoTracking()
                        .Where(x => x.Id == project.Id).Select(x => x.TeamId).SingleAsync();
                    if (originalTeamId != project.TeamId)
                        context.RoleTeamPermissions.RemoveRange(await context.RoleTeamPermissions
                            .Where(x => x.ProjectId == project.Id).ToListAsync());
                    context.Entry(project).State = EntityState.Modified;
                }
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        }


        public async Task DeleteAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            var project = await context.Projects.FindAsync(id);

            if (project != null)
            {
                context.RoleTeamPermissions.RemoveRange(await context.RoleTeamPermissions.Where(x => x.ProjectId == id).ToListAsync());
                context.Projects.Remove(project);
                await context.SaveChangesAsync();
            }
        }


        public async Task<bool> SaveChangesAsync()
        {
            await using var context = await _factory.CreateDbContextAsync();

            return (await context.SaveChangesAsync()) >= 0;
        }


        public async Task<Project?> GetByIdWithMembersAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.Projects
                .Include(p => p.Members)
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        public async Task<IEnumerable<Project>> GetByStaffIdAsync(int staffId)
        {
            await using var db = await _factory.CreateDbContextAsync();

            return await db.Projects
                .Include(p => p.Team)
                .Include(p => p.Members)
                .Include(p => p.Phases)
                .Where(p => p.Members.Any(m => m.StaffId == staffId))
                .ToListAsync();
        }
    }
}
