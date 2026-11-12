using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Repositories;

internal static class TaskLifecycleGuard
{
    // Hold the persisted project row until the write commits. Project lifecycle
    // updates must acquire an incompatible row lock, including updates outside WBS.
    internal static async Task<Project> LockEditableAsync(ApplicationDbContext db, int projectId)
    {
        var project = await db.Projects.FromSqlInterpolated($"SELECT * FROM [Projects] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {projectId}")
            .AsNoTracking().SingleOrDefaultAsync();
        if (project == null || !TaskProjectLifecycleRules.CanMutate(project.Status, project.IsActive, project.ArchivedAtUtc.HasValue))
            throw new UnauthorizedAccessException("This project's tasks are read-only. Refresh to see its current lifecycle.");
        return project;
    }

    internal static void CheckExecution(WBSPhaseValuesDTO requested, TaskDetail? saved)
    {
        if (requested.TaskStatus != (saved?.TaskStatus ?? WBSDefaults.TASK_STATUS_NOT_STARTED) ||
            requested.ActualStartDate != saved?.ActualStartDate || requested.ActualEndDate != saved?.ActualEndDate ||
            requested.ActualManHour != saved?.ActualManHours)
            throw new UnauthorizedAccessException("Inactive projects allow planning changes only. Status, actual dates and actual hours must remain unchanged.");
    }

    internal static void CheckExecution(TaskDetail requested, TaskDetail? saved) => CheckExecution(new WBSPhaseValuesDTO
    {
        TaskStatus = requested.TaskStatus, ActualStartDate = requested.ActualStartDate,
        ActualEndDate = requested.ActualEndDate, ActualManHour = requested.ActualManHours
    }, saved);
}
