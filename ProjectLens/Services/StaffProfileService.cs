using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services;

public sealed record StaffProfile(
    string Name, string EmployeeId, DateTime JoinDate, string? PhotoUrl,
    string? Department, string? Team, string? Role);

public interface IStaffProfileService
{
    Task<StaffProfile?> GetCurrentAsync(CancellationToken cancellationToken = default);
}

public sealed class StaffProfileService(
    AuthenticationStateProvider authenticationStateProvider,
    IDbContextFactory<ApplicationDbContext> contextFactory) : IStaffProfileService
{
    public async Task<StaffProfile?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var user = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var staffId) || staffId <= 0)
            return null;

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        // Project only profile fields. Password, NRC and date of birth are never loaded.
        var staff = await db.Staffs.AsNoTracking()
            .Where(staff => staff.Id == staffId)
            .Select(staff => new
            {
                staff.Name, staff.StaffId, staff.JoinDate, staff.PhotoUrl,
                Membership = staff.TeamMemberships.Where(member => member.IsCurrent)
                    .OrderByDescending(member => member.AssignedDate)
                    .ThenByDescending(member => member.Id)
                    .Select(member => new
                    {
                        Department = member.Team.Department.Name,
                        Team = member.Team.Name,
                        Role = member.Role.Name
                    }).FirstOrDefault()
            }).SingleOrDefaultAsync(cancellationToken);

        return staff is null ? null : new StaffProfile(
            staff.Name, staff.StaffId, staff.JoinDate, staff.PhotoUrl,
            staff.Membership?.Department, staff.Membership?.Team, staff.Membership?.Role);
    }
}
