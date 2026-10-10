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

        public ProjectService(IProjectRepository repository, IMemberAssignedProjectRepository memberRepository, IProjectPhaseRepository projectPhaseRepository)
        {
            _repository = repository;
            _memberRepository = memberRepository;
            _projectPhaseRepository = projectPhaseRepository;
        }

        public async Task<IEnumerable<ProjectResponseDto>> GetAllProjectsAsync()
        {
            var projects = await _repository.GetAllAsync();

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


            project.Name = dto.Name;
            project.PlanStartDate = dto.PlanStartDate;
            project.PlanEndDate = dto.PlanEndDate;
            project.IsActive = dto.IsActive;


            var existingMembers = project.Members
                .Select(x => x.StaffId)
                .ToList();


            var newMembers = dto.SelectedMemberIds;


            // Remove deleted members
            var removeMembers = project.Members
                .Where(x =>
                    !newMembers.Contains(x.StaffId)
                    &&
                    x.StaffId != currentUserId) // keep owner
                .ToList();


            foreach (var member in removeMembers)
            {
                //await _memberRepository.DeleteAsync(member.Id);
            }



            // Add new members
            foreach (var staffId in newMembers)
            {
                if (existingMembers.Contains(staffId))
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


            var existingPhases = await _projectPhaseRepository.GetByProjectIdAsync(id);

            var existingPhaseIds = existingPhases
                .Select(x => x.PhaseMasterId)
                .ToList();

            var newPhaseIds = dto.SelectedPhaseIds;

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


            await _repository.UpdateAsync(project);

        }

        public async Task<List<int>> GetAssignedMemberIdsAsync(int projectId)
        {
            var project = await _repository.GetByIdWithMembersAsync(projectId);

            if (project == null)
            {
                return new List<int>();
            }

            return project.Members
                .Select(m => m.StaffId)
                .ToList();
        }

        public async Task DeleteProjectAsync(int id)
        {
            await _repository.DeleteAsync(id);
            await _repository.SaveChangesAsync();
        }

        public async Task<IEnumerable<ProjectResponseDto>> GetProjectsByTeamIdAsync(int teamId)
        {
            // Make sure your IProjectRepository has a way to get projects by TeamId, or filter via GetAllAsync()
            var projects = await _repository.GetAllAsync();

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
                             MemberCount = p.Members.Count,
                    PhaseCount = p.Phases.Count
                });
        }
        public async Task<List<int>> GetAssignedPhaseIdsAsync(int projectId)
        {
            var phases = await _projectPhaseRepository.GetByProjectIdAsync(projectId);

            return phases
                .Select(x => x.PhaseMasterId)
                .ToList();
        }

        public async Task<IEnumerable<ProjectResponseDto>> GetProjectsByStaffIdAsync(int staffId)
        {
            var projects = await _repository.GetByStaffIdAsync(staffId);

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
