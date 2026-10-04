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

        public async Task<SystemSetting?> GetByKeyAsync(
            string key)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            return await context.SystemSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Key == key);
        }

        public async Task<string?> GetValueAsync(
            string key)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            return await context.SystemSettings
                .AsNoTracking()
                .Where(x => x.Key == key)
                .Select(x => x.Value)
                .FirstOrDefaultAsync();
        }
    }
}