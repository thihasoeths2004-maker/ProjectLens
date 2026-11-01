using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace ProjectLens.Components.Layout;

// Let NavLink update both the active class and aria-current on every navigation.
public sealed class DashboardNavLink : NavLink
{
    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    protected override bool ShouldMatch(string currentUriAbsolute)
    {
        var path = Navigation.ToBaseRelativePath(currentUriAbsolute)
            .Split('?', '#')[0].Trim('/');
        return path.Equals("", StringComparison.OrdinalIgnoreCase)
            || path.Equals("dashboard", StringComparison.OrdinalIgnoreCase)
            || path.Equals("dashboard/tasks", StringComparison.OrdinalIgnoreCase);
    }
}
