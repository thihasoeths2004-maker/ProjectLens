using System.Data;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure.Validation;

namespace ProjectLens.Application.Repositories;

public partial class ProjectRepository
{
    public async Task UpdateWithAssignmentsAsync(Project values, IReadOnlyCollection<int> memberIds,
        IReadOnlyCollection<int> phaseIds, int assignedById)
    {
        var selectedMembers = memberIds.ToHashSet();
        var selectedPhases = phaseIds.ToHashSet();
        await using var coordinator = await _factory.CreateDbContextAsync();
        await coordinator.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await _factory.CreateDbContextAsync();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            // Take the same name-range lock as creation/import before loading the aggregate.
            var name = await ProjectNameGuard.EnsureAvailableAsync(db, values.TeamId, values.Name, values.Id);
            var project = await db.Projects.Include(p => p.Members)
                .Include(p => p.Phases).ThenInclude(p => p.PhaseMaster)
                .AsSplitQuery().SingleOrDefaultAsync(p => p.Id == values.Id)
                ?? throw new InvalidOperationException("This project no longer exists. Refresh the project list.");
            if (project.TeamId != values.TeamId)
                throw new UnauthorizedAccessException("A project cannot be moved between teams through this form.");

            var removedPhases = project.Phases.Where(p => !selectedPhases.Contains(p.PhaseMasterId)).ToArray();
            foreach (var phase in removedPhases)
            {
                var reason = await ProjectPhaseRepository.GetDeletionBlockReasonAsync(db, phase.Id);
                if (reason is not null) throw new ArgumentException($"Phase '{phase.PhaseMaster.Name}'. {reason}");
            }

            project.Name = name;
            project.PlanStartDate = values.PlanStartDate;
            project.PlanEndDate = values.PlanEndDate;
            project.ActualStartDate = values.ActualStartDate;
            project.ActualEndDate = values.ActualEndDate;
            project.Status = values.Status;
            project.IsActive = values.IsActive;
            project.Remark = values.Remark;

            var today = DateOnly.FromDateTime(DateTime.Today);
            foreach (var assignment in project.Members.Where(m => !selectedMembers.Contains(m.StaffId) &&
                         (m.IsCurrent || m.EndDate == null)))
            {
                assignment.IsCurrent = false;
                assignment.EndDate = today;
            }
            foreach (var staffId in selectedMembers.Order())
            {
                var history = project.Members.Where(m => m.StaffId == staffId)
                    .OrderByDescending(m => m.IsCurrent && m.EndDate == null)
                    .ThenByDescending(m => m.StartDate).ThenByDescending(m => m.Id).ToArray();
                if (history.FirstOrDefault() is not { } assignment)
                    project.Members.Add(new MemberAssignedProject
                    {
                        StaffId = staffId, AssignedById = assignedById, StartDate = today,
                        CreatedDate = DateTime.UtcNow, IsCurrent = true
                    });
                else if (!assignment.IsCurrent || assignment.EndDate.HasValue)
                {
                    assignment.IsCurrent = true;
                    assignment.EndDate = null;
                    assignment.StartDate = today;
                    assignment.AssignedById = assignedById;
                }
                foreach (var duplicate in history.Skip(1))
                {
                    duplicate.IsCurrent = false;
                    duplicate.EndDate ??= today;
                }
            }

            var existingPhases = project.Phases.Select(p => p.PhaseMasterId).ToHashSet();
            db.ProjectPhases.RemoveRange(removedPhases);
            foreach (var phaseId in selectedPhases.Except(existingPhases))
                project.Phases.Add(new ProjectPhase { PhaseMasterId = phaseId });

            // Audit entries produced by SaveChanges share this transaction too.
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        });
    }
}
