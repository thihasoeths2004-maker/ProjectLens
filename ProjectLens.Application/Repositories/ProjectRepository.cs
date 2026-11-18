using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Internal;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Validation;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Repositories
{
    public partial class ProjectRepository : IProjectRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;

        public ProjectRepository(IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }

        public async Task<List<ProjectCalendarTaskDto>> GetCalendarTasksAsync(int projectId, int staffId, DateOnly from, DateOnly through, bool includeAllTasks = false, CancellationToken cancellationToken = default)
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            var start = from.ToDateTime(TimeOnly.MinValue);
            var end = through.ToDateTime(TimeOnly.MaxValue);
            return await db.TaskDetails.AsNoTracking()
                .Where(d => d.ProjectPhase.ProjectId == projectId && (includeAllTasks || d.StaffId == staffId || d.InternalReviewerId == staffId))
                .Where(d => d.PlanStartDate >= start && d.PlanStartDate <= end || d.PlanEndDate >= start && d.PlanEndDate <= end ||
                    d.ActualStartDate >= start && d.ActualStartDate <= end || d.ActualEndDate >= start && d.ActualEndDate <= end)
                .OrderBy(d => d.Task.Name).ThenBy(d => d.ProjectPhaseId)
                .Select(d => new ProjectCalendarTaskDto(d.TaskId, d.ProjectPhaseId, d.Task.Name, d.ProjectPhase.PhaseMaster.Name,
                    d.TaskStatus, d.StaffId == staffId, d.InternalReviewerId == staffId, d.PlanStartDate, d.PlanEndDate,
                    d.ActualStartDate, d.ActualEndDate, d.Remark, d.Staff == null ? null : d.Staff.Name)).ToListAsync(cancellationToken);
        }

        public async Task<List<ProjectLens.Shared.DTOs.ProjectMemberDto>> GetMembersAsync(int projectId, bool includeWorkload, CancellationToken cancellationToken = default)
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            var assignments = await db.MemberAssignedProjects.AsNoTracking()
                .Where(m => m.ProjectId == projectId && m.IsCurrent && m.EndDate == null)
                .Select(m => new { m.StaffId, m.Staff.Name, Code = m.Staff.StaffId, m.StartDate })
                .ToListAsync(cancellationToken);
            var members = assignments.GroupBy(m => m.StaffId).Select(g => g.OrderByDescending(m => m.StartDate).First())
                .OrderBy(m => m.Name).ThenBy(m => m.StaffId).ToList();
            if (!includeWorkload || members.Count == 0)
                return members.Select(m => new ProjectLens.Shared.DTOs.ProjectMemberDto(m.StaffId, m.Name, m.Code, m.StartDate)).ToList();

            // Small read-only projections; no entity graphs or write transactions.
            var work = await db.TaskDetails.AsNoTracking().Where(d => d.ProjectPhase.ProjectId == projectId)
                .Select(d => new { d.TaskId, d.StaffId, d.InternalReviewerId, d.TaskStatus, d.ManHours, d.ActualManHours, d.PlanEndDate, d.ActualEndDate })
                .ToListAsync(cancellationToken);
            var today = ExternalReviewRules.Today(DateTimeOffset.UtcNow).ToDateTime(TimeOnly.MinValue);
            var assessed = work.GroupBy(d => d.TaskId).ToDictionary(g => g.Key, g =>
                WBSProgressTaskRules.Assess(WBSProgressTaskFacts.FromPhases(g.Select(d => new WBSTaskDetailDTO
                {
                    TaskStatus = d.TaskStatus, PlanEndDate = d.PlanEndDate, ActualEndDate = d.ActualEndDate,
                    PlanManHour = d.ManHours, ActualManHour = d.ActualManHours
                })), today));
            var live = await db.Projects.AnyAsync(p => p.Id == projectId && p.ArchivedAtUtc == null && p.IsActive &&
                p.Status == ProjectLens.Domain.Enums.ProjectStatus.Active, cancellationToken);
            static bool IsOpen(byte? status) => status is 0 or 1 or 3;
            var owned = work.Where(d => d.StaffId.HasValue).ToLookup(d => d.StaffId!.Value);
            var reviews = work.Where(d => d.InternalReviewerId.HasValue && (d.TaskStatus == 0 || d.TaskStatus == 1 || d.TaskStatus == 3))
                .ToLookup(d => d.InternalReviewerId!.Value);
            return members.Select(m =>
            {
                var phases = owned[m.StaffId].ToList();
                var tasks = phases.Select(d => d.TaskId).Distinct().Select(id => assessed[id]).ToList();
                return new ProjectLens.Shared.DTOs.ProjectMemberDto(m.StaffId, m.Name, m.Code, m.StartDate,
                    tasks.Count, tasks.Count(t => t.Status == 2),
                    reviews[m.StaffId].Select(d => d.TaskId).Distinct().Count(),
                    phases.Any(d => d.ManHours.HasValue) ? phases.Sum(d => d.ManHours) : null,
                    phases.Any(d => d.ActualManHours.HasValue) ? phases.Sum(d => d.ActualManHours) : null,
                    tasks.Count(t => IsOpen(t.Status)), live ? tasks.Count(t => IsOpen(t.Status) && t.IsDeadlineOverdue == true) : null);
            }).ToList();
        }

        public async Task<IEnumerable<Project>> GetAllAsync()
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.Projects
                .Include(p => p.Team)
                .Include(p => p.Members)
                .Include(p => p.Phases)
                .AsSplitQuery()
                .AsNoTracking()
                .ToListAsync();
        }

        public async Task<Project?> GetByIdAsync(int id)
        {
            using var context = _factory.CreateDbContext();

            return await context.Projects
                .Include(p => p.Team)
                .Include(p => p.Members)
                .Include(p => p.Phases)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id);
        }


        public async Task AddAsync(Project project)
        {
            await SaveWithUniqueNameAsync(project, create: true);
        }


        public async Task UpdateAsync(Project project)
        {
            await SaveWithUniqueNameAsync(project, create: false);
        }

        private async Task SaveWithUniqueNameAsync(Project project, bool create)
        {
            await using var strategyContext = await _factory.CreateDbContextAsync();
            await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = await _factory.CreateDbContextAsync();
                await using var transaction = await context.Database.BeginTransactionAsync();
                project.Name = await ProjectNameGuard.EnsureAvailableAsync(context,
                    project.TeamId, project.Name, create ? null : project.Id);
                var saved = project;
                if (create)
                {
                    // Keep generated identities local to this retry attempt. Save the
                    // parent first so child audit records have its real project ID.
                    saved = new Project();
                    context.Entry(saved).CurrentValues.SetValues(project);
                    if (project.SystemSetting is not null)
                        saved.SystemSetting = new SystemSetting { Value = project.SystemSetting.Value };
                    await context.Projects.AddAsync(saved);
                    await context.SaveChangesAsync();
                    foreach (var member in project.Members)
                        saved.Members.Add(new MemberAssignedProject
                        {
                            StaffId = member.StaffId, AssignedById = member.AssignedById,
                            StartDate = member.StartDate, EndDate = member.EndDate,
                            CreatedDate = member.CreatedDate, IsCurrent = member.IsCurrent
                        });
                    foreach (var phase in project.Phases)
                        saved.Phases.Add(new ProjectPhase { PhaseMasterId = phase.PhaseMasterId });
                }
                else
                {
                    var originalTeamId = await context.Projects.AsNoTracking()
                        .Where(x => x.Id == project.Id).Select(x => x.TeamId).SingleAsync();
                    if (originalTeamId != project.TeamId)
                        context.RoleTeamPermissions.RemoveRange(await context.RoleTeamPermissions
                            .Where(x => x.ProjectId == project.Id).ToListAsync());
                    context.Entry(project).State = EntityState.Modified;
                }
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
                if (create)
                {
                    project.Id = saved.Id;
                    if (project.SystemSetting is not null && saved.SystemSetting is not null)
                    {
                        project.SystemSetting.Id = saved.SystemSetting.Id;
                        project.SystemSetting.ProjectId = saved.Id;
                    }
                    foreach (var (original, persisted) in project.Members.Zip(saved.Members))
                    { original.Id = persisted.Id; original.ProjectId = saved.Id; }
                    foreach (var (original, persisted) in project.Phases.Zip(saved.Phases))
                    { original.Id = persisted.Id; original.ProjectId = saved.Id; }
                }
            });
        }


        public async Task DeleteAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            var project = await context.Projects.FindAsync(id);

            if (project != null)
            {
                context.RoleTeamPermissions.RemoveRange(await context.RoleTeamPermissions.Where(x => x.ProjectId == id).ToListAsync());
                context.Projects.Remove(project);
                await context.SaveChangesAsync();
            }
        }


        public async Task<bool> SaveChangesAsync()
        {
            await using var context = await _factory.CreateDbContextAsync();

            return (await context.SaveChangesAsync()) >= 0;
        }


        public async Task<Project?> GetByIdWithMembersAsync(int id)
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.Projects
                .Include(p => p.Members)
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        public async Task<IEnumerable<Project>> GetByStaffIdAsync(int staffId)
        {
            await using var db = await _factory.CreateDbContextAsync();

            return await db.Projects
                .Include(p => p.Team)
                .Include(p => p.Members)
                .Include(p => p.Phases)
                .Where(p => p.Members.Any(m => m.StaffId == staffId))
                .ToListAsync();
        }
    }
}
