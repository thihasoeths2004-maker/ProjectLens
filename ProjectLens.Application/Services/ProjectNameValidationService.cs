using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services;

// A read-only preflight for the editor; the repository still enforces uniqueness at save time.
public sealed class ProjectNameValidationService(
    IDbContextFactory<ApplicationDbContext> factory, IProjectAuthorization authorization)
{
    public async Task<bool> IsAvailableAsync(ProjectSaveRequestDto request)
    {
        await using var db = await factory.CreateDbContextAsync();
        if (request.Id > 0)
        {
            await authorization.EnsureAsync(request.Id, "projects.edit");
            if (!await db.Projects.AnyAsync(p => p.Id == request.Id && p.TeamId == request.TeamId))
                throw new UnauthorizedAccessException("The project does not belong to this team.");
        }
        else
            await authorization.EnsureTeamManagementAsync(request.TeamId, requireTeamGrant: true, permissionKey: "projects.create");

        if (string.IsNullOrWhiteSpace(request.Name)) return false;
        var names = await db.Projects.AsNoTracking()
            .Where(p => p.TeamId == request.TeamId && p.Id != request.Id)
            .Select(p => p.Name).ToListAsync();
        return !names.Any(name => string.Equals(name.Trim(), request.Name.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
