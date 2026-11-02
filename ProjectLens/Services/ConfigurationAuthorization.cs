using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ProjectLens.Application.Interfaces.Services;

namespace ProjectLens.Services;

public static class ConfigurationAuthorization
{
    public const string HolidaysAccess = "HolidaysConfigurationAccess";
    public const string PermissionsAccess = "RolePermissionsConfigurationAccess";
    public const string OrganizationAccess = "OrganizationConfigurationAccess";
    public const string DepartmentsAccess = "DepartmentsConfigurationAccess";
    public const string TeamsAccess = "TeamsConfigurationAccess";
    public const string RolesAccess = "RolesConfigurationAccess";
    public const string PhasesAccess = "PhasesConfigurationAccess";

    public static IServiceCollection AddConfigurationAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.AddPolicy(HolidaysAccess, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ConfigurationPermissionRequirement("holidays.manage")));
            options.AddPolicy(PermissionsAccess, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ConfigurationPermissionRequirement("permissions.manage")));
            options.AddPolicy(OrganizationAccess, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ConfigurationPermissionRequirement("organization.departments.manage", "organization.teams.manage",
                    "organization.roles.manage", "organization.phases.manage")));
            options.AddPolicy(DepartmentsAccess, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ConfigurationPermissionRequirement("organization.departments.manage")));
            options.AddPolicy(TeamsAccess, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ConfigurationPermissionRequirement("organization.teams.manage")));
            options.AddPolicy(RolesAccess, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ConfigurationPermissionRequirement("organization.roles.manage")));
            options.AddPolicy(PhasesAccess, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ConfigurationPermissionRequirement("organization.phases.manage")));
        });
        services.AddScoped<IAuthorizationHandler, ConfigurationPermissionHandler>();
        return services;
    }
}

internal sealed record ConfigurationPermissionRequirement(params string[] PermissionKeys) : IAuthorizationRequirement;

internal sealed class ConfigurationPermissionHandler(IPermissionService permissions)
    : AuthorizationHandler<ConfigurationPermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
        ConfigurationPermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var staffId) || staffId <= 0)
            return;

        var hasTeam = int.TryParse(context.User.FindFirstValue("team_id"), out var teamId) && teamId > 0;
        // A non-administrator must have a current team context. Administrators may be
        // unassigned, so their database-backed administrator record is checked with no
        // team restriction instead of trusting a potentially stale role claim.
        if (!hasTeam && !await permissions.IsAdministratorAsync(staffId)) return;

        // PermissionService owns the persisted Administrator and role/team checks.
        // Keeping this lookup at the selected team prevents a grant in another team
        // from exposing configuration pages in the current session.
        foreach (var key in requirement.PermissionKeys)
        {
            if (!await permissions.HasPermissionAsync(staffId, key, hasTeam ? teamId : null)) continue;
            context.Succeed(requirement);
            break;
        }
    }
}
