using Microsoft.EntityFrameworkCore;

namespace ProjectLens.Infrastructure.Validation;

public static class ProjectNameGuard
{
    // Call inside the same transaction as the write. Lock the team's name range
    // so concurrent form/import requests cannot both pass the duplicate check.
    public static async Task<string> EnsureAvailableAsync(ApplicationDbContext db,
        int teamId, string name, int? excludingProjectId = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Project name is required.", nameof(name));
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Project name validation requires a write transaction.");

        var normalized = name.Trim();
        var projects = await db.Projects.FromSqlInterpolated($"""
            SELECT * FROM [Projects] WITH (UPDLOCK, HOLDLOCK) WHERE [TeamId] = {teamId}
            """).AsNoTracking().Select(p => new { p.Id, p.Name }).ToListAsync();
        if (projects.Any(p => p.Id != excludingProjectId &&
            string.Equals(p.Name.Trim(), normalized, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("A project with this name already exists in this team, including archived projects. Choose a different name.", nameof(name));
        return normalized;
    }
}
