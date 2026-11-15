using Microsoft.EntityFrameworkCore;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed partial class AtlasInsightsTools
{
    // One compact result replaces member-by-member detail queries and model-side counting.
    internal async Task<string> GetTeamOpenAssignmentsAsync(int teamId, int projectId, int take, int deadlinesPerMember)
    {
        var actor = await Actor();
        if (teamId == 0) teamId = await currentUser.GetTeamIdAsync() ?? throw new ArgumentException("Select a team.");
        if (!await permissions.IsAdministratorAsync(actor) && teamId != await currentUser.GetTeamIdAsync())
            throw new UnauthorizedAccessException("Open assignments are limited to your own team.");
        if (projectId < 0) throw new ArgumentException("Use projectId=0 for the whole team, or a positive project ID.");
        var taskIds = await permissions.GetAccessibleProjectIdsAsync(actor, "tasks.view", teamId);
        var progressIds = await permissions.GetAccessibleProjectIdsAsync(actor, "tasks.progress.view", teamId);
        var allowed = taskIds.Intersect(progressIds).Where(id => projectId == 0 || id == projectId).ToArray();
        if (allowed.Length == 0) throw new UnauthorizedAccessException("Task and progress permissions are required for these assignments.");
        take = Math.Clamp(take, 1, 20);
        deadlinesPerMember = Math.Clamp(deadlinesPerMember, 1, 10);
        await using var db = await factory.CreateDbContextAsync();
        var currentMembers = db.TeamMembers.Where(m => m.TeamId == teamId && m.IsCurrent).Select(m => m.StaffId).Distinct();
        var openPhases = db.TaskDetails.AsNoTracking().Where(d => d.StaffId.HasValue && currentMembers.Contains(d.StaffId.Value) &&
            d.ProjectPhase.Project.TeamId == teamId && allowed.Contains(d.ProjectPhase.ProjectId) &&
            d.ProjectPhase.Project.ArchivedAtUtc == null && (d.TaskStatus == 0 || d.TaskStatus == 1 || d.TaskStatus == 3));
        var assignments = openPhases.Select(d => new { StaffId = d.StaffId!.Value, ProjectId = d.ProjectPhase.ProjectId, d.TaskId }).Distinct();
        var rankings = assignments.GroupBy(a => a.StaffId).Select(g => new { StaffId = g.Key, OpenTasks = g.Count() });
        var memberCount = await rankings.CountAsync();
        var taskCount = await assignments.Select(a => new { a.ProjectId, a.TaskId }).Distinct().CountAsync();
        var ranked = await rankings.OrderByDescending(a => a.OpenTasks).ThenBy(a => a.StaffId).Take(take).ToListAsync();
        var selected = ranked.Select(a => a.StaffId).ToArray();
        var today = Today.ToDateTime(TimeOnly.MinValue);
        var upcoming = await openPhases.Where(d => selected.Contains(d.StaffId!.Value) && d.PlanEndDate >= today)
            .GroupBy(d => new { StaffId = d.StaffId!.Value, ProjectId = d.ProjectPhase.ProjectId,
                ProjectName = d.ProjectPhase.Project.Name, d.TaskId, TaskName = d.Task.Name })
            .Select(g => new { g.Key.StaffId, g.Key.ProjectId, g.Key.ProjectName, g.Key.TaskId, g.Key.TaskName,
                DueDate = g.Min(d => d.PlanEndDate) }).ToListAsync();
        var pastDue = await openPhases.Where(d => selected.Contains(d.StaffId!.Value) && d.PlanEndDate < today)
            .Select(d => new { StaffId = d.StaffId!.Value, ProjectId = d.ProjectPhase.ProjectId, d.TaskId }).Distinct()
            .GroupBy(d => d.StaffId).Select(g => new { StaffId = g.Key, Count = g.Count() }).ToListAsync();
        var names = await users.GetStaffNamesByIdsAsync(selected);
        var projectName = projectId > 0 ? await db.Projects.Where(p => p.Id == projectId && p.TeamId == teamId).Select(p => p.Name).SingleOrDefaultAsync() : null;
        return Json(new {
            TeamId = teamId, ProjectId = projectId == 0 ? (int?)null : projectId, ProjectName = projectName, AsOfDate = Today, SourceUrl = "/task-details",
            TotalMembersWithOpenTasks = memberCount, TotalDistinctOpenAssignedTasks = taskCount,
            ReturnedMembers = ranked.Count, MoreMembers = memberCount > ranked.Count,
            Members = ranked.Select(member => new {
                member.StaffId, Name = names.GetValueOrDefault(member.StaffId, "Unknown staff"), member.OpenTasks,
                PastDueAssignedTasks = pastDue.FirstOrDefault(p => p.StaffId == member.StaffId)?.Count ?? 0,
                UpcomingDeadlines = upcoming.Where(d => d.StaffId == member.StaffId).OrderBy(d => d.DueDate)
                    .ThenBy(d => d.ProjectId).ThenBy(d => d.TaskId).Take(deadlinesPerMember)
                    .Select(d => new { d.ProjectId, d.ProjectName, d.TaskId, d.TaskName, DueDate = d.DueDate?.ToString("yyyy-MM-dd") }),
                UpcomingTaskCount = upcoming.Count(d => d.StaffId == member.StaffId)
            }),
            Definition = "Open assignments have at least one assigned Not started, In progress or On hold phase. Each project/task counts once per member. Counts cover all dates and all authorized non-archived projects in the team. Shared tasks can count for multiple members.",
            DeadlineDefinition = "Upcoming means the earliest remaining assigned phase due on or after the business date for each task. Past-due counts describe saved open-phase planned dates, not WBS actual-delivery assessments. These are phase commitments, not inferred overall task delivery dates or capacity ratings."
        });
    }
}
