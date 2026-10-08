using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

// Run the real startup initializer against a disposable database, never the application database.
var server = args.FirstOrDefault() ?? @".\SQLEXPRESS";
var databaseName = $"ProjectLensPermissionChecks_{Guid.NewGuid():N}";
var connection = new SqlConnectionStringBuilder
{
    DataSource = server,
    InitialCatalog = databaseName,
    IntegratedSecurity = true,
    TrustServerCertificate = true,
    ConnectTimeout = 15
};
var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
var factory = new CheckDbFactory(options);
try
{
    await StaffDataInitializer.InitializeAsync(factory);
    int roleId, teamAId, teamBId, staffId, staffViewId, projectViewId;
    await using (var db = factory.CreateDbContext())
    {
        Check(await db.Permissions.AnyAsync(), "First startup creates the permission catalog.");
        Check(!await db.RoleTeamPermissions.AnyAsync(), "First startup does not grant non-administrator access.");

        var role = new Role { Name = "Project Manager" };
        var teamA = new Team { Name = "Team A" };
        var teamB = new Team { Name = "Team B" };
        var department = new Department { Name = "Engineering" };
        var staff = new Staff { StaffId = "PM001", Name = "Project Manager", Password = "unused", NRC = "test",
            BtithDay = new DateTime(1990, 1, 1), JoinDate = new DateTime(2020, 1, 1) };
        db.AddRange(role, teamA, teamB, department, staff);
        await db.SaveChangesAsync();
        db.TeamMembers.Add(new TeamMember { StaffId = staff.Id, RoleId = role.Id, TeamId = teamA.Id,
            DepartmentId = department.Id, IsCurrent = true, StartDate = DateTime.UtcNow, AssignedDate = DateTime.UtcNow });
        await db.SaveChangesAsync();
        roleId = role.Id; teamAId = teamA.Id; teamBId = teamB.Id; staffId = staff.Id;
        staffViewId = await db.Permissions.Where(x => x.Key == "staff.view").Select(x => x.Id).SingleAsync();
        projectViewId = await db.Permissions.Where(x => x.Key == "projects.view").Select(x => x.Id).SingleAsync();
    }
    var permissions = new PermissionService(factory);
    await permissions.SaveAsync(1, roleId, [teamAId, teamBId],
        new Dictionary<int, bool?> { [staffViewId] = true, [projectViewId] = true });
    Check(await permissions.HasPermissionAsync(staffId, "staff.view", teamAId), "Explicit administrator approval grants Staff access.");

    await permissions.SaveAsync(1, roleId, [teamAId], new Dictionary<int, bool?> { [staffViewId] = false });
    Check(!await permissions.HasPermissionAsync(staffId, "staff.view", teamAId), "Revocation takes effect before restart.");

    await StaffDataInitializer.InitializeAsync(new CheckDbFactory(options));
    await StaffDataInitializer.InitializeAsync(new CheckDbFactory(options));
    permissions = new PermissionService(new CheckDbFactory(options));
    Check(!await permissions.HasPermissionAsync(staffId, "staff.view", teamAId), "Staff access stays revoked across repeated startup runs.");
    Check(await permissions.HasPermissionAsync(staffId, "projects.view", teamAId), "Unrelated approved permissions survive restart.");
    await using (var db = factory.CreateDbContext())
        Check(await db.RoleTeamPermissions.AnyAsync(x => x.RoleId == roleId && x.TeamId == teamBId && x.PermissionId == staffViewId),
            "Another team's approved Staff permission survives restart.");

    var catalog = await permissions.GetPermissionsAsync();
    await permissions.SaveAsync(1, roleId, [teamAId, teamBId], catalog.ToDictionary(x => x.Id, _ => (bool?)false));
    await StaffDataInitializer.InitializeAsync(new CheckDbFactory(options));
    await using (var db = factory.CreateDbContext())
    {
        Check(!await db.RoleTeamPermissions.AnyAsync(), "Revoking every permission does not trigger automatic reseeding.");
        // Simulate introducing a catalog entry on a later version, without changing grants.
        var definition = await db.Permissions.SingleAsync(x => x.Key == "tasks.delete");
        db.Permissions.Remove(definition);
        db.Roles.Add(new Role { Name = "New role" });
        db.Teams.Add(new Team { Name = "New team" });
        await db.SaveChangesAsync();
    }
    await StaffDataInitializer.InitializeAsync(new CheckDbFactory(options));
    await using (var db = factory.CreateDbContext())
    {
        Check(await db.Permissions.AnyAsync(x => x.Key == "tasks.delete"), "Startup can add missing permission definitions.");
        Check(!await db.RoleTeamPermissions.AnyAsync(), "New definitions, roles, and teams receive no automatic grants.");
    }
    Check(await permissions.HasPermissionAsync(1, "staff.view"), "Administrator access remains available.");
    Console.WriteLine("All permission restart regression checks passed.");
}
finally
{
    // This factory only addresses the uniquely generated test database above.
    if (!databaseName.StartsWith("ProjectLensPermissionChecks_", StringComparison.Ordinal) ||
        databaseName.Length != "ProjectLensPermissionChecks_".Length + 32)
        throw new InvalidOperationException("Refusing to clean up an unexpected database name.");
    await using var cleanup = factory.CreateDbContext();
    await cleanup.Database.EnsureDeletedAsync();
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException($"FAIL: {message}");
    Console.WriteLine($"PASS: {message}");
}

sealed class CheckDbFactory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext() => new(options);
}
