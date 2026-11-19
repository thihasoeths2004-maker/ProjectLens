using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IProjectRepository
    {
        Task<List<ProjectLens.Shared.DTOs.ProjectCalendarTaskDto>> GetCalendarTasksAsync(int projectId, int staffId, DateOnly from, DateOnly through, bool includeAllTasks = false, CancellationToken cancellationToken = default);
        Task<List<ProjectLens.Shared.DTOs.ProjectMemberDto>> GetMembersAsync(int projectId, bool includeWorkload, CancellationToken cancellationToken = default);
        Task<IEnumerable<Project>> GetAllAsync();
        Task<Project?> GetByIdAsync(int id);
        Task AddAsync(Project project);
        Task UpdateAsync(Project project);
        Task UpdateWithAssignmentsAsync(Project project, IReadOnlyCollection<int> memberIds,
            IReadOnlyCollection<int> phaseIds, int assignedById);
        Task<bool> SaveChangesAsync();

        Task<Project?> GetByIdWithMembersAsync(int id);

        Task<IEnumerable<Project>> GetByStaffIdAsync(int staffId);
    }
}
