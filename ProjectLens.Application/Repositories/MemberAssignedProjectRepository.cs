using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;

namespace ProjectLens.Application.Repositories;

public class MemberAssignedProjectRepository(IDbContextFactory<ApplicationDbContext> factory)
    : IMemberAssignedProjectRepository
{
    public Task AddAsync(MemberAssignedProject member) => ChangeAsync(member.ProjectId, member.StaffId, async db =>
    {
        var assignments = await db.MemberAssignedProjects
            .Where(x => x.ProjectId == member.ProjectId && x.StaffId == member.StaffId)
            .OrderByDescending(x => x.IsCurrent && x.EndDate == null)
            .ThenByDescending(x => x.StartDate).ThenByDescending(x => x.Id).ToListAsync();
        var assignment = assignments.FirstOrDefault();
        if (assignment is null)
        {
            db.MemberAssignedProjects.Add(new MemberAssignedProject
            {
                ProjectId = member.ProjectId, StaffId = member.StaffId, AssignedById = member.AssignedById,
                StartDate = member.StartDate, CreatedDate = member.CreatedDate, IsCurrent = true
            });
        }
        else if (!assignment.IsCurrent || assignment.EndDate.HasValue)
        {
            assignment.IsCurrent = true;
            assignment.EndDate = null;
            assignment.StartDate = member.StartDate;
            assignment.AssignedById = member.AssignedById;
        }
        // Preserve legacy rows/task references, but allow only one current assignment.
        foreach (var duplicate in assignments.Skip(1))
        {
            duplicate.IsCurrent = false;
            duplicate.EndDate ??= member.StartDate;
        }
    });

    public Task EndAssignmentAsync(int projectId, int staffId, DateOnly endDate) => ChangeAsync(projectId, staffId, async db =>
    {
        var assignments = await db.MemberAssignedProjects
            .Where(x => x.ProjectId == projectId && x.StaffId == staffId && (x.IsCurrent || x.EndDate == null))
            .ToListAsync();
        foreach (var assignment in assignments)
        {
            assignment.EndDate = endDate;
            assignment.IsCurrent = false;
        }
    });

    private async Task ChangeAsync(int projectId, int staffId, Func<ApplicationDbContext, Task> change)
    {
        await using var coordinator = await factory.CreateDbContextAsync();
        await coordinator.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var resource = $"ProjectLens.ProjectMember:{projectId}:{staffId}";
            await db.Database.ExecuteSqlInterpolatedAsync($"DECLARE @result int; EXEC @result = sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000; IF @result < 0 THROW 51000, 'Project membership is busy. Please retry.', 1;");
            await change(db);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });
    }

    public async Task SaveChangesAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.SaveChangesAsync();
    }
}
