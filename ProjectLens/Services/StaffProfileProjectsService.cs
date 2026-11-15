using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services;

public enum ProfileAssignmentStatus { Current, Upcoming, Ended, Unknown }

public sealed record StaffProfileProject(int ProjectId, string Name, string? TeamName, bool IsActive,
    DateOnly? PlanStartDate, DateOnly? PlanEndDate, DateOnly AssignmentStartDate, DateOnly? AssignmentEndDate)
{
    public ProfileAssignmentStatus AssignmentStatus(DateOnly today)
    {
        if (AssignmentStartDate == default || AssignmentEndDate < AssignmentStartDate) return ProfileAssignmentStatus.Unknown;
        if (AssignmentStartDate > today) return ProfileAssignmentStatus.Upcoming;
        if (AssignmentEndDate < today) return ProfileAssignmentStatus.Ended;
        return ProfileAssignmentStatus.Current;
    }
}

public sealed record StaffProfileProjectAssignment(int AssignmentId, StaffProfileProject Project);

public interface IStaffProfileProjectsRepository
{
    Task<IReadOnlyList<StaffProfileProjectAssignment>> GetAssignedAsync(int staffId,
        CancellationToken cancellationToken = default);
}

public sealed class StaffProfileProjectsRepository(IDbContextFactory<ApplicationDbContext> contextFactory)
    : IStaffProfileProjectsRepository
{
    public async Task<IReadOnlyList<StaffProfileProjectAssignment>> GetAssignedAsync(int staffId,
        CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await CreateQuery(db, staffId).ToListAsync(cancellationToken);
    }

    internal static IQueryable<StaffProfileProjectAssignment> CreateQuery(ApplicationDbContext db, int staffId) =>
        db.MemberAssignedProjects.AsNoTracking().Where(member => member.StaffId == staffId)
            .Select(member => new StaffProfileProjectAssignment(member.Id,
                new StaffProfileProject(member.ProjectId, member.Project.Name, member.Project.Team.Name,
                    member.Project.IsActive, member.Project.PlanStartDate, member.Project.PlanEndDate,
                    member.StartDate, member.EndDate)));
}

public interface IStaffProfileProjectsService
{
    Task<IReadOnlyList<StaffProfileProject>> GetCurrentAsync(CancellationToken cancellationToken = default);
}

public sealed class StaffProfileProjectsService(AuthenticationStateProvider authenticationStateProvider,
    IStaffProfileProjectsRepository repository) : IStaffProfileProjectsService
{
    public async Task<IReadOnlyList<StaffProfileProject>> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var user = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var staffId) || staffId <= 0)
            return [];

        var assignments = await repository.GetAssignedAsync(staffId, cancellationToken);
        return Summarize(assignments, DateOnly.FromDateTime(DateTime.Today));
    }

    internal static IReadOnlyList<StaffProfileProject> Summarize(IEnumerable<StaffProfileProjectAssignment> assignments, DateOnly today) =>
        assignments.GroupBy(assignment => assignment.Project.ProjectId)
            // One card per project: current period, nearest upcoming period, then latest ended period.
            .Select(group => group.OrderBy(assignment => assignment.Project.AssignmentStatus(today))
                .ThenBy(assignment => assignment.Project.AssignmentStatus(today) == ProfileAssignmentStatus.Upcoming
                    ? assignment.Project.AssignmentStartDate : DateOnly.MaxValue)
                .ThenByDescending(assignment => assignment.Project.AssignmentStartDate)
                .ThenByDescending(assignment => assignment.AssignmentId).First().Project)
            .OrderByDescending(project => project.IsActive)
            .ThenBy(project => project.AssignmentStatus(today))
            .ThenBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(project => project.ProjectId).ToArray();
}
