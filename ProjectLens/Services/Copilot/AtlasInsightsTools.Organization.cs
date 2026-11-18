using Microsoft.EntityFrameworkCore;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed partial class AtlasInsightsTools
{
    internal async Task<string> GetOrganizationAsync(string category = "summary", int skip = 0, int take = 25)
    {
        category = category?.Trim().ToLowerInvariant() ?? "summary";
        if (category is not ("summary" or "departments" or "teams" or "roles" or "phases"))
            throw new ArgumentException("Choose summary, departments, teams, roles, or phases.");
        var caller = await AtlasAccessScope.LoadAsync(factory, currentUser);
        // Match the Organization page's persisted, selected-team permission checks.
        var available = new List<string>();
        foreach (var item in new[] { "departments", "teams", "roles", "phases" })
            if ((category == "summary" || category == item) &&
                await permissions.HasPermissionAsync(caller.ActorId, $"organization.{item}.manage", caller.TeamId))
                available.Add(item);
        if (available.Count == 0 || category != "summary" && !available.Contains(category))
            throw AtlasAccessScope.Denied();

        await using var db = await factory.CreateDbContextAsync();
        if (category == "summary")
        {
            var counts = new Dictionary<string, int>();
            foreach (var item in available)
                counts[item] = item switch
                {
                    "departments" => await db.Departments.CountAsync(), "teams" => await db.Teams.CountAsync(),
                    "roles" => await db.Roles.CountAsync(), _ => await db.PhaseMasters.CountAsync()
                };
            return Json(new { ResultKind = "organization", Category = category, Counts = counts, AsOfDate = Today,
                SourceUrl = "/organization-configuration",
                Definition = "Exact organization catalogue counts for permitted categories only. An omitted category is unavailable, not zero. These are configured teams, not current-team members or accessible projects." });
        }

        // Only configured names/department relationships; no staff or permission-grant records.
        var query = category switch
        {
            "departments" => db.Departments.AsNoTracking().Select(d => new OrganizationRow { Reference=d.Id, Name=d.Name }),
            "teams" => db.Teams.AsNoTracking().Select(t => new OrganizationRow { Reference=t.Id, Name=t.Name, Department=t.Department.Name }),
            "roles" => db.Roles.AsNoTracking().Select(r => new OrganizationRow { Reference=r.Id, Name=r.Name }),
            _ => db.PhaseMasters.AsNoTracking().Select(p => new OrganizationRow { Reference=p.Id, Name=p.Name })
        };
        var count = await query.CountAsync();
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 100);
        var rows = await query.OrderBy(r => r.Name).ThenBy(r => r.Reference).Skip(skip).Take(take).ToListAsync();
        return Json(new { ResultKind = "organization", Category = category, TotalCount = count, Offset = skip,
            ReturnedCount = rows.Count, NextOffset = skip + rows.Count < count ? (int?)(skip + rows.Count) : null,
            Rows = rows.Select(r => new { r.Name, r.Department }), AsOfDate = Today, SourceUrl = "/organization-configuration",
            Definition = "Exact complete configured-category count before paging. Rows are names only. For team counts use this TotalCount, never the roster size, project count or returned page size." });
    }

    private sealed class OrganizationRow
    {
        public int Reference { get; init; }
        public string Name { get; init; } = "";
        public string? Department { get; init; }
    }
}
