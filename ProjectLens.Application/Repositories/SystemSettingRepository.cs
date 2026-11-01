using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Application.Repositories
{
    public class SystemSettingRepository : ISystemSettingRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;

        public SystemSettingRepository(
            IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }

        public async Task<SystemSetting?> GetByProjectIdAsync(int projectId)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            return await context.SystemSettings
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.ProjectId == projectId);
        }

        public async Task<int?> GetProjectTeamIdAsync(int projectId)
        {
            await using var context = await _factory.CreateDbContextAsync();
            return await context.Projects.AsNoTracking().Where(x => x.Id == projectId)
                .Select(x => (int?)x.TeamId).SingleOrDefaultAsync();
        }

        public async Task SetValueAsync(int projectId, decimal value)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            var project = await context.Projects.Include(x => x.SystemSetting)
                .SingleOrDefaultAsync(x => x.Id == projectId)
                ?? throw new InvalidOperationException("The project no longer exists.");
            if (project.SystemSetting is null)
                project.SystemSetting = new SystemSetting { ProjectId = projectId, Value = value };
            else
                project.SystemSetting.Value = value;
            await context.SaveChangesAsync();
        }
    }
}
