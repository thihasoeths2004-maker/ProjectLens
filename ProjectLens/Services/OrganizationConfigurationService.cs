using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services;

public sealed record OrganizationConfigurationData(
    IReadOnlyList<Department> Departments,
    IReadOnlyList<Team> Teams,
    IReadOnlyList<Role> Roles,
    IReadOnlyList<PhaseMaster> Phases, OrganizationConfigurationAccess Access);

public sealed record OrganizationConfigurationAccess(bool Departments, bool Teams, bool Roles, bool Phases);

public enum OrganizationValidationField { Name, Department }

public sealed record OrganizationConfigurationResult(bool Succeeded, string? Error = null,
    OrganizationValidationField? ValidationField = null);

public sealed class OrganizationConfigurationService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication,
    IAuthorizationService authorization)
{
    public async Task<OrganizationConfigurationData> GetDataAsync(CancellationToken cancellationToken = default)
    {
        var access = await GetAccessAsync();
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var departmentQuery = db.Departments.AsNoTracking();
        if (access.Departments) departmentQuery = departmentQuery.Include(x => x.Teams);
        var departments = access.Departments || access.Teams ? await departmentQuery
            .OrderBy(x => x.Name).ToListAsync(cancellationToken) : [];
        var teams = access.Teams ? await db.Teams.AsNoTracking().Include(x => x.Department)
            .OrderBy(x => x.Name).ToListAsync(cancellationToken) : [];
        var roles = access.Roles ? await db.Roles.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken) : [];
        var phases = access.Phases ? await db.PhaseMasters.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken) : [];
        return new(departments, teams, roles, phases, access);
    }

    public Task<OrganizationConfigurationResult> SavePhaseAsync(int id, string? name,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.PhasesAccess, async db =>
    {
        var normalized = NormalizeName(name);
        if (normalized is null) return InvalidName("Enter a phase name of 1 to 100 characters.");
        if (await db.PhaseMasters.AnyAsync(x => x.Id != id && x.Name == normalized, cancellationToken))
            return InvalidName("A phase with this name already exists.");
        var phase = id == 0 ? new PhaseMaster() : await db.PhaseMasters.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (phase is null) return Invalid("The phase no longer exists. Refresh and try again.");
        phase.Name = normalized;
        if (id == 0) db.PhaseMasters.Add(phase);
        return Success();
    }, cancellationToken);

    public Task<OrganizationConfigurationResult> DeletePhaseAsync(int id,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.PhasesAccess, async db =>
    {
        var phase = await db.PhaseMasters.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (phase is null) return Invalid("The phase no longer exists. Refresh and try again.");
        if (await db.ProjectPhases.AnyAsync(x => x.PhaseMasterId == id, cancellationToken))
            return Invalid("This phase is in use by a project and cannot be deleted.");
        db.PhaseMasters.Remove(phase);
        return Success();
    }, cancellationToken);

    public Task<OrganizationConfigurationResult> SaveDepartmentAsync(int id, string? name,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.DepartmentsAccess, async db =>
    {
        var normalized = NormalizeName(name);
        if (normalized is null) return InvalidName("Enter a department name.");
        if (await db.Departments.AnyAsync(x => x.Id != id && x.Name.ToUpper() == normalized.ToUpper(), cancellationToken))
            return InvalidName("A department with this name already exists.");
        var department = id == 0 ? new Department() : await db.Departments.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (department is null) return Invalid("The department no longer exists. Refresh and try again.");
        department.Name = normalized;
        if (id == 0) db.Departments.Add(department);
        return Success();
    }, cancellationToken);

    public Task<OrganizationConfigurationResult> SaveTeamAsync(int id, string? name, int departmentId,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.TeamsAccess, async db =>
    {
        var normalized = NormalizeName(name);
        if (normalized is null) return InvalidName("Enter a team name.");
        if (!await db.Departments.AnyAsync(x => x.Id == departmentId, cancellationToken))
            return new(false, "Select a valid department.", OrganizationValidationField.Department);
        if (await db.Teams.AnyAsync(x => x.Id != id && x.DepartmentId == departmentId && x.Name.ToUpper() == normalized.ToUpper(), cancellationToken))
            return InvalidName("A team with this name already exists in the selected department.");
        var team = id == 0 ? new Team() : await db.Teams.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (team is null) return Invalid("The team no longer exists. Refresh and try again.");
        team.Name = normalized;
        team.DepartmentId = departmentId;
        if (id == 0) db.Teams.Add(team);
        return Success();
    }, cancellationToken);

    public Task<OrganizationConfigurationResult> SaveRoleAsync(int id, string? name,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.RolesAccess, async db =>
    {
        var normalized = NormalizeName(name);
        if (normalized is null) return InvalidName("Enter a role name.");
        if (string.Equals(normalized, AuthorizationRoles.Administrator, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, AuthorizationRoles.ProjectManager, StringComparison.OrdinalIgnoreCase))
            return InvalidName("Administrator and Project Manager are initialized automatically and cannot be created or renamed here.");
        var normalizedKey = normalized.ToUpperInvariant();
        if (await db.Roles.AnyAsync(x => x.Id != id && EF.Property<string>(x, "NormalizedName") == normalizedKey, cancellationToken))
            return InvalidName("A role with this name already exists.");
        var role = id == 0 ? new Role() : await db.Roles.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (role is null) return Invalid("The role no longer exists. Refresh and try again.");
        if (id != 0 && (role.Name == AuthorizationRoles.Administrator || role.Name == AuthorizationRoles.ProjectManager))
            return Invalid("The Administrator and Project Manager role identities are protected.");
        role.Name = normalized;
        if (id == 0) db.Roles.Add(role);
        return Success();
    }, cancellationToken);

    public Task<OrganizationConfigurationResult> DeleteDepartmentAsync(int id,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.DepartmentsAccess, async db =>
    {
        var department = await db.Departments.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (department is null) return Invalid("The department no longer exists. Refresh and try again.");
        if (await db.Teams.AnyAsync(x => x.DepartmentId == id, cancellationToken))
            return Invalid("Remove this department's teams before deleting it.");
        db.Departments.Remove(department);
        return Success();
    }, cancellationToken);

    public Task<OrganizationConfigurationResult> DeleteTeamAsync(int id,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.TeamsAccess, async db =>
    {
        var team = await db.Teams.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (team is null) return Invalid("The team no longer exists. Refresh and try again.");
        if (await db.TeamMembers.AnyAsync(x => x.TeamId == id, cancellationToken) ||
            await db.Projects.AnyAsync(x => x.TeamId == id, cancellationToken) ||
            await db.RoleTeamPermissions.AnyAsync(x => x.TeamId == id, cancellationToken))
            return Invalid("This team is in use and cannot be deleted.");
        db.Teams.Remove(team);
        return Success();
    }, cancellationToken);

    public Task<OrganizationConfigurationResult> DeleteRoleAsync(int id,
        CancellationToken cancellationToken = default) => WriteAsync(ConfigurationAuthorization.RolesAccess, async db =>
    {
        var role = await db.Roles.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (role is null) return Invalid("The role no longer exists. Refresh and try again.");
        if (string.Equals(role.Name, AuthorizationRoles.Administrator, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(role.Name, AuthorizationRoles.ProjectManager, StringComparison.OrdinalIgnoreCase))
            return Invalid("The Administrator and Project Manager roles are protected.");
        if (await db.TeamMembers.AnyAsync(x => x.RoleId == id, cancellationToken) ||
            await db.RoleTeamPermissions.AnyAsync(x => x.RoleId == id, cancellationToken))
            return Invalid("This role is in use and cannot be deleted.");
        db.Roles.Remove(role);
        return Success();
    }, cancellationToken);

    private async Task<OrganizationConfigurationResult> WriteAsync(
        string policy, Func<ApplicationDbContext, Task<OrganizationConfigurationResult>> action,
        CancellationToken cancellationToken)
    {
        await EnsureAuthorizedAsync(policy);
        await using var strategyContext = await contextFactory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var result = await action(db);
            if (result.Succeeded)
            {
                try { await db.SaveChangesAsync(cancellationToken); }
                catch (DbUpdateException ex) when (ex.Entries.Any(e => e.Entity is PhaseMaster) &&
                    ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
                { return InvalidName("A phase with this name already exists."); }
                catch (DbUpdateException ex) when (ex.Entries.Any(e => e.Entity is PhaseMaster) &&
                    ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 547 })
                { return Invalid("This phase is in use by a project and cannot be deleted."); }
                catch (DbUpdateException ex) when (ex.Entries.Any(e => e.Entity is Role) &&
                    ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
                { return InvalidName("A role with this name already exists."); }
                await transaction.CommitAsync(cancellationToken);
            }
            return result;
        });
    }

    private async Task<OrganizationConfigurationAccess> GetAccessAsync()
    {
        await EnsureAuthorizedAsync(ConfigurationAuthorization.OrganizationAccess);
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        async Task<bool> Allowed(string policy) => (await authorization.AuthorizeAsync(user, null, policy)).Succeeded;
        return new(await Allowed(ConfigurationAuthorization.DepartmentsAccess), await Allowed(ConfigurationAuthorization.TeamsAccess),
            await Allowed(ConfigurationAuthorization.RolesAccess), await Allowed(ConfigurationAuthorization.PhasesAccess));
    }
    private async Task EnsureAuthorizedAsync(string policy)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        if (!(await authorization.AuthorizeAsync(user, null, policy)).Succeeded)
            throw new UnauthorizedAccessException("The corresponding Organization configuration permission is required for the current team.");
    }

    private static string? NormalizeName(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized.Length > 100 ? null : normalized;
    }

    private static OrganizationConfigurationResult Success() => new(true);
    private static OrganizationConfigurationResult InvalidName(string message) => new(false, message, OrganizationValidationField.Name);
    private static OrganizationConfigurationResult Invalid(string message) => new(false, message);
}
