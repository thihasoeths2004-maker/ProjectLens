using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Services;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal sealed record AtlasAccessScope(int ActorId, int? TeamId, bool Administrator, string ActorName)
{
    internal static async Task<AtlasAccessScope> LoadAsync(IDbContextFactory<ApplicationDbContext> factory, ICurrentUserService user) =>
        await LoadAsync(factory, await user.GetUserIdAsync(), await user.GetTeamIdAsync(), await user.IsAuthenticatedAsync());

    internal static async Task<AtlasAccessScope> LoadAsync(IDbContextFactory<ApplicationDbContext> factory, int? actor, int? team, bool authenticated)
    {
        if (!authenticated || actor is not > 0) throw Denied();
        await using var db = await factory.CreateDbContextAsync();
        var account = await db.Staffs.AsNoTracking().Where(s => s.Id == actor)
            .Select(s => new { s.Name, Administrator = s.StaffId == "Admin001" || s.TeamMemberships.Any(m => m.IsCurrent && m.Role.Name == "Administrator") }).SingleOrDefaultAsync();
        if (account is null) throw Denied();
        if (!account.Administrator && (team is not > 0 || !await db.TeamMembers.AsNoTracking().AnyAsync(m => m.StaffId == actor && m.TeamId == team && m.IsCurrent)))
            throw Denied();
        return new(actor.Value, team, account.Administrator, account.Name);
    }

    internal async Task EnsureProjectAsync(IDbContextFactory<ApplicationDbContext> factory, int projectId)
    {
        await using var db = await factory.CreateDbContextAsync();
        if (projectId <= 0 || !await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId && (Administrator || p.TeamId == TeamId))) throw Denied();
    }
    internal static UnauthorizedAccessException Denied() => new("This information is not available within your current access.");
}
