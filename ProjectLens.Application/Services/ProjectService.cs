using Microsoft.EntityFrameworkCore.Internal;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services
{
    public class ProjectService : IProjectService
    {
        private readonly IProjectRepository _repository;
        private readonly IMemberAssignedProjectRepository _memberRepository;
        private readonly IProjectPhaseRepository _projectPhaseRepository;
        private readonly IProjectAuthorization _authorization;

        public ProjectService(IProjectRepository repository, IMemberAssignedProjectRepository memberRepository, IProjectPhaseRepository projectPhaseRepository,
            IProjectAuthorization authorization)
        {
            _repository = repository;
            _memberRepository = memberRepository;
            _projectPhaseRepository = projectPhaseRepository;
            _authorization = authorization;
        }

        public async Task<IEnumerable<ProjectResponseDto>> GetAllProjectsAsync()
        {
            var allowedIds = (await _authorization.GetAccessibleIdsAsync("projects.view")).ToHashSet();
            var projects = (await _repository.GetAllAsync()).Where(x => allowedIds.Contains(x.Id));

            // Map Entity list to Response DTO list
            return projects.Select(p => new ProjectResponseDto
            {
                Id = p.Id,
                Name = p.Name,
                TeamId = p.TeamId,
                TeamName = p.Team?.Name ?? "Manual Placeholder Team", // Falls back gracefully
                PlanStartDate = p.PlanStartDate,
                PlanEndDate = p.PlanEndDate,
                ActualStartDate = p.ActualStartDate,
                ActualEndDate = p.ActualEndDate,
                IsActive = p.IsActive,
                MemberCount = p.Members.Count,
                PhaseCount = p.Phases.Count
            });;
        }

        public async Task<ProjectResponseDto?> GetProjectByIdAsync(int id)
        {
            await _authorization.EnsureReadAsync(id);
            var p = await _repository.GetByIdAsync(id);
            if (p == null) return null;

            return new ProjectResponseDto
            {
                Id = p.Id,
                Name = p.Name,
                TeamId = p.TeamId,
                TeamName = p.Team?.Name ?? "Manual Placeholder Team",
                PlanStartDate = p.PlanStartDate,
                PlanEndDate = p.PlanEndDate,
                ActualStartDate = p.ActualStartDate,
                ActualEndDate = p.ActualEndDate,
                IsActive = p.IsActive,
                   MemberCount = p.Members.Count,
                PhaseCount = p.Phases.Count
            };
        }

        public async Task CreateProjectAsync(
    ProjectSaveRequestDto dto,
    int currentUserId)
        {
            await _authorization.EnsureTeamManagementAsync(dto.TeamId, currentUserId, requireTeamGrant: true);
            var project = new Project
            {
                Name = dto.Name,
                TeamId = dto.TeamId,
                PlanStartDate = dto.PlanStartDate,
                PlanEndDate = dto.PlanEndDate,
                IsActive = dto.IsActive
            };


            // Insert Project
            await _repository.AddAsync(project);


            var today = DateOnly.FromDateTime(DateTime.Today);


            // Add creator automatically
            await _memberRepository.AddAsync(
                new MemberAssignedProject
                {
                    ProjectId = project.Id,
                    StaffId = currentUserId,

                    AssignedById = currentUserId,

                    StartDate = today,
                    CreatedDate = DateTime.UtcNow
                });


            // Add selected members
            foreach (var staffId in dto.SelectedMemberIds)
            {
                // avoid duplicate creator
                if (staffId == currentUserId)
                    continue;


                await _memberRepository.AddAsync(
                    new MemberAssignedProject
                    {
                        ProjectId = project.Id,
                        StaffId = staffId,

                        AssignedById = currentUserId,

                        StartDate = today,
                        CreatedDate = DateTime.UtcNow
                    });
            }
            foreach (var phaseId in dto.SelectedPhaseIds)
            {
                await _projectPhaseRepository.AddAsync(
                    new ProjectPhase
                    {
                        ProjectId = project.Id,
                        PhaseMasterId = phaseId
                    });
            }
        }

        public async Task UpdateProjectAsync(
        int id,
        ProjectSaveRequestDto dto,
        int currentUserId)
        {
            var project = await _repository.GetByIdWithMembersAsync(id);

            if (project == null)
                throw new Exception("Project not found");

            await _authorization.EnsureAsync(id, "projects.manage");
            await _authorization.EnsureTeamManagementAsync(project.TeamId, currentUserId);
            if (dto.TeamId != project.TeamId) throw new UnauthorizedAccessException("A project cannot be moved between teams through this form.");

            // Update project fields first.
            project.Name = dto.Name;
            project.PlanStartDate = dto.PlanStartDate;
            project.PlanEndDate = dto.PlanEndDate;
            project.IsActive = dto.IsActive;

            await _repository.UpdateAsync(project);

            // Selected members in the form.
            var newMembers = (dto.SelectedMemberIds ?? new List<int>())
                .Distinct()
                .ToHashSet();

            // Only assignments that are currently active.
            var activeMembers = project.Members
                .Where(x => x.EndDate == null)
                .ToList();

            var existingActiveMemberIds = activeMembers
                .Select(x => x.StaffId)
                .ToHashSet();

            // End assignments for members removed from the project.
            // Keep the current owner assigned.
            var removeMembers = activeMembers
                .Where(x =>
                    !newMembers.Contains(x.StaffId) &&
                    x.StaffId != currentUserId)
                .ToList();

            foreach (var member in removeMembers)
            {
                await _memberRepository.EndAssignmentAsync(
                    id,
                    member.StaffId,
                    DateOnly.FromDateTime(DateTime.Today));
            }

            // Add members who don't currently have an active assignment.
            foreach (var staffId in newMembers)
            {
                if (existingActiveMemberIds.Contains(staffId))
                    continue;

                await _memberRepository.AddAsync(
                    new MemberAssignedProject
                    {
                        ProjectId = id,
                        StaffId = staffId,
                        AssignedById = currentUserId,
                        StartDate = DateOnly.FromDateTime(DateTime.Today),
                        CreatedDate = DateTime.UtcNow
                    });
            }

            // Synchronize project phases.
            var existingPhases =
                await _projectPhaseRepository.GetByProjectIdAsync(id);

            var existingPhaseIds = existingPhases
                .Select(x => x.PhaseMasterId)
                .ToHashSet();

            var newPhaseIds = (dto.SelectedPhaseIds ?? new List<int>())
                .ToHashSet();

            var phasesToRemove = existingPhases
                .Where(x => !newPhaseIds.Contains(x.PhaseMasterId))
                .ToList();

            foreach (var phase in phasesToRemove)
            {
                await _projectPhaseRepository.DeleteAsync(phase.Id);
            }

            foreach (var phaseId in newPhaseIds)
            {
                if (existingPhaseIds.Contains(phaseId))
                    continue;

                await _projectPhaseRepository.AddAsync(
                    new ProjectPhase
                    {
                        ProjectId = id,
                        PhaseMasterId = phaseId
                    });
            }
        }

        public async Task<List<int>> GetAssignedMemberIdsAsync(int projectId)
        {
            await _authorization.EnsureReadAsync(projectId);
            var project = await _repository.GetByIdWithMembersAsync(projectId);

            if (project == null)
            {
                return new List<int>();
            }

            return project.Members
                .Where(m => m.EndDate == null)
                .Select(m => m.StaffId)
                .Distinct()
                .ToList();
        }

        public async Task DeleteProjectAsync(int id)
        {
            await _authorization.EnsureAsync(id, "projects.manage");
            await _repository.DeleteAsync(id);
            await _repository.SaveChangesAsync();
        }

        public async Task<IEnumerable<ProjectResponseDto>> GetProjectsByTeamIdAsync(int teamId)
        {
            // Make sure your IProjectRepository has a way to get projects by TeamId, or filter via GetAllAsync()
            var allowedIds = (await _authorization.GetAccessibleIdsAsync("projects.view", teamId)).ToHashSet();
            var projects = (await _repository.GetAllAsync()).Where(x => allowedIds.Contains(x.Id));

            return projects
                .Where(p => p.TeamId == teamId)
                .Select(p => new ProjectResponseDto
                {
                    Id = p.Id,
                    Name = p.Name,
                    PlanStartDate = p.PlanStartDate,
                    PlanEndDate = p.PlanEndDate,
                    IsActive = p.IsActive,
                    TeamId = p.TeamId,
                    MemberCount = p.Members.Count(m => m.EndDate == null),
                    PhaseCount = p.Phases.Count
                });
        }
        public async Task<List<int>> GetAssignedPhaseIdsAsync(int projectId)
        {
            await _authorization.EnsureReadAsync(projectId);
            var phases = await _projectPhaseRepository.GetByProjectIdAsync(projectId);

            return phases
                .Select(x => x.PhaseMasterId)
                .ToList();
        }

        public async Task<IEnumerable<ProjectResponseDto>> GetProjectsByStaffIdAsync(int staffId)
        {
            // Authorization is based on the authenticated actor, never the caller-supplied staff ID.
            var allowedIds = (await _authorization.GetAccessibleIdsAsync("projects.view")).ToHashSet();
            var projects = (await _repository.GetAllAsync()).Where(x => allowedIds.Contains(x.Id));

            return projects.Select(p => new ProjectResponseDto
            {
                Id = p.Id,
                Name = p.Name,
                TeamId = p.TeamId,
                TeamName = p.Team?.Name ?? "Manual Placeholder Team",
                PlanStartDate = p.PlanStartDate,
                PlanEndDate = p.PlanEndDate,
                ActualStartDate = p.ActualStartDate,
                ActualEndDate = p.ActualEndDate,
                IsActive = p.IsActive,
                MemberCount = p.Members.Count,
                PhaseCount = p.Phases.Count
            });
        }
    }
}
