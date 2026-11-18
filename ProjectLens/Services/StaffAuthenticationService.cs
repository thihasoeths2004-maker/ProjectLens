using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Security;

namespace ProjectLens.Services;

public sealed record AuthenticatedStaff(
    int Id, string StaffId, string Name, string Role, int? TeamId, int AuthenticationVersion, bool MustChangePassword);

public sealed class StaffAuthenticationService(IDbContextFactory<ApplicationDbContext> contextFactory)
{
    public async Task<AuthenticatedStaff?> AuthenticateAsync(
        string staffId, string password, CancellationToken cancellationToken = default)
    {
        var normalizedStaffId = staffId.Trim();
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var staff = await db.Staffs.AsNoTracking()
            .Where(x => x.StaffId == normalizedStaffId)
            .Select(x => new
            {
                x.Id,
                x.StaffId,
                x.Name,
                x.Password,
                x.AuthenticationVersion,
                x.MustChangePassword,
                HasMemberships = x.TeamMemberships.Any(),
                Membership = x.TeamMemberships.Where(m => m.IsCurrent)
                    .OrderByDescending(m => m.Role.Name == AuthorizationRoles.Administrator)
                    .ThenBy(m => m.Id)
                    .Select(m => new { m.TeamId, Role = m.Role.Name })
                    .FirstOrDefault()
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (staff is null || !StaffPasswordHasher.Verify(password, staff.Password)) return null;

        var isAdmin = staff.StaffId.Equals(BootstrapAdministrator.StaffId, StringComparison.OrdinalIgnoreCase);
        if (!isAdmin && staff.HasMemberships && staff.Membership is null) return null;
        return new AuthenticatedStaff(
            staff.Id,
            staff.StaffId,
            staff.Name,
            isAdmin ? AuthorizationRoles.Administrator : staff.Membership?.Role ?? AuthorizationRoles.Staff,
            staff.Membership?.TeamId,
            staff.AuthenticationVersion,
            staff.MustChangePassword);
    }
}

public static class AuthorizationRoles
{
    public const string Administrator = ProjectLens.Domain.Entities.PermissionScope.AdministratorRole;
    public const string ProjectManager = ProjectLens.Domain.Entities.PermissionScope.ProjectManagerRole;
    public const string Staff = "Staff";
}
