using Microsoft.EntityFrameworkCore.Internal;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Domain.Enums;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services
{
    public class ProjectService : IProjectService
    {
        private readonly IProjectRepository _repository;
        private readonly IMemberAssignedProjectRepository _memberRepository;
        private readonly IProjectPhaseRepository _projectPhaseRepository;
        private readonly IProjectAuthorization _authorization;
        private readonly ProjectLens.Shared.Services.ICurrentUserService? _currentUser;

        public ProjectService(IProjectRepository repository, IMemberAssignedProjectRepository memberRepository, IProjectPhaseRepository projectPhaseRepository,
            IProjectAuthorization authorization, ProjectLens.Shared.Services.ICurrentUserService? currentUser = null)
        {
            _repository = repository;
            _memberRepository = memberRepository;
            _projectPhaseRepository = projectPhaseRepository;
            _authorization = authorization;
            _currentUser = currentUser;
        }

        public async Task<List<ProjectCalendarTaskDto>> GetCalendarTasksAsync(int projectId, DateOnly from, DateOnly through, bool personalOnly = false, CancellationToken cancellationToken = default)
        {
            if (_currentUser is null || !await _currentUser.IsAuthenticatedAsync() || await _currentUser.GetUserIdAsync() is not int actor || actor <= 0)
                throw new UnauthorizedAccessException("Sign in to view the task calendar.");
            await _authorization.EnsureAsync(projectId, "projects.view");
            await _authorization.EnsureAsync(projectId, "tasks.view");
            if (through < from || through.DayNumber - from.DayNumber > 62)
                throw new ArgumentException("Choose a calendar range of up to two months.");
            // Resolve the scope on the server; requesting project tasks never grants access.
            var includeAllTasks = !personalOnly && await _authorization.CanAsync(projectId, "tasks.create");
            return await _repository.GetCalendarTasksAsync(projectId, actor, from, through, includeAllTasks, cancellationToken);
        }

        public async Task<List<ProjectMemberDto>> GetMembersAsync(int projectId, CancellationToken cancellationToken = default)
        {
            await _authorization.EnsureAsync(projectId, "projects.view");
            cancellationToken.ThrowIfCancellationRequested();
            var showWorkload = await _authorization.CanAsync(projectId, "tasks.view") &&
                await _authorization.CanAsync(projectId, "tasks.progress.view");
            return await _repository.GetMembersAsync(projectId, showWorkload, cancellationToken);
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
                Status = NormalizeStatus(p),
                Remark = p.Remark,
                ArchivedAtUtc = p.ArchivedAtUtc,
                MemberCount = p.Members.Where(m => m.IsCurrent && m.EndDate == null).Select(m => m.StaffId).Distinct().Count(),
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
                Status = NormalizeStatus(p),
                Remark = p.Remark,
                ArchivedAtUtc = p.ArchivedAtUtc,
                   MemberCount = p.Members.Where(m => m.IsCurrent && m.EndDate == null).Select(m => m.StaffId).Distinct().Count(),
                PhaseCount = p.Phases.Count
            };
        }

        public async Task CreateProjectAsync(
    ProjectSaveRequestDto dto,
    int currentUserId)
        {
            await _authorization.EnsureTeamManagementAsync(dto.TeamId, currentUserId, requireTeamGrant: true, permissionKey: "projects.create");
            ValidateProjectDates(dto);

            var project = new Project
            {
                SystemSetting = new SystemSetting { Value = ProjectLens.Shared.Constants.ProjectWorkingHours.Default },
                Name = dto.Name,
                TeamId = dto.TeamId,
                PlanStartDate = dto.PlanStartDate,
                PlanEndDate = dto.PlanEndDate,
                IsActive = IsExecutionStatus(dto.Status),
                Status = dto.Status,
                ActualStartDate = dto.ActualStartDate,
                ActualEndDate = dto.ActualEndDate,
                Remark = NormalizeRemark(dto.Remark)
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

            await _authorization.EnsureAsync(id, "projects.edit");
            await _authorization.EnsureTeamManagementAsync(project.TeamId, currentUserId);
            if (dto.TeamId != project.TeamId) throw new UnauthorizedAccessException("A project cannot be moved between teams through this form.");
            ValidateProjectDates(dto);

            var existingPhases = await _projectPhaseRepository.GetByProjectIdAsync(id);
            var newPhaseIds = (dto.SelectedPhaseIds ?? new List<int>()).ToHashSet();
            var phasesToRemove = existingPhases.Where(x => !newPhaseIds.Contains(x.PhaseMasterId)).ToList();
            // Reject before saving project fields or changing member assignments.
            foreach (var phase in phasesToRemove)
            {
                var reason = await _projectPhaseRepository.GetDeletionBlockReasonAsync(phase.Id);
                if (reason is not null)
                    throw new ArgumentException($"Phase '{phase.PhaseMaster.Name}'. {reason}");
            }

            // Update project fields after validating phase removals.
            project.Name = dto.Name;
            project.PlanStartDate = dto.PlanStartDate;
            project.PlanEndDate = dto.PlanEndDate;
            project.IsActive = IsExecutionStatus(dto.Status);
            project.Status = dto.Status;
            project.ActualStartDate = dto.ActualStartDate;
            project.ActualEndDate = dto.ActualEndDate;
            project.Remark = NormalizeRemark(dto.Remark);

            await _repository.UpdateAsync(project);

            // Selected members in the form.
            var newMembers = (dto.SelectedMemberIds ?? new List<int>())
                .Distinct()
                .ToHashSet();

            // Only assignments that are currently active.
            var activeMembers = project.Members
                .Where(x => x.IsCurrent && x.EndDate == null)
                .ToList();

            var existingActiveMemberIds = activeMembers
                .Select(x => x.StaffId)
                .ToHashSet();

            // End assignments for members removed from the project.
            // The selected IDs determine the current project members.
            var removeMembers = activeMembers
                .Where(x =>
                    !newMembers.Contains(x.StaffId))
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
            var existingPhaseIds = existingPhases
                .Select(x => x.PhaseMasterId)
                .ToHashSet();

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
                .Where(m => m.IsCurrent && m.EndDate == null)
                .Select(m => m.StaffId)
                .Distinct()
                .ToList();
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
                     ActualStartDate = p.ActualStartDate,
                     ActualEndDate = p.ActualEndDate,
                    IsActive = p.IsActive,
                    Status = NormalizeStatus(p),
                    Remark = p.Remark,
                    ArchivedAtUtc = p.ArchivedAtUtc,
                    TeamId = p.TeamId,
                    MemberCount = p.Members.Where(m => m.IsCurrent && m.EndDate == null).Select(m => m.StaffId).Distinct().Count(),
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
            var today = DateOnly.FromDateTime(DateTime.Today);
            var projects = (await _repository.GetAllAsync()).Where(x => allowedIds.Contains(x.Id) &&
                x.Members.Any(m => m.StaffId == staffId && m.IsCurrent && m.EndDate == null && m.StartDate <= today));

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
                Status = NormalizeStatus(p),
                Remark = p.Remark,
                ArchivedAtUtc = p.ArchivedAtUtc,
                MemberCount = p.Members.Where(m => m.IsCurrent && m.EndDate == null).Select(m => m.StaffId).Distinct().Count(),
                PhaseCount = p.Phases.Count
            });
        }
        private static ProjectStatus NormalizeStatus(Project project) =>
            project.Status == ProjectStatus.Active && !project.IsActive
                ? ProjectStatus.Inactive
                : project.Status;

        private static bool IsExecutionStatus(ProjectStatus status) =>
            status is ProjectStatus.Active or ProjectStatus.OnHold;

        private static string? NormalizeRemark(string? remark) =>
            string.IsNullOrWhiteSpace(remark) ? null : remark.Trim();

        private static void ValidateProjectDates(ProjectSaveRequestDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Name))
                throw new ArgumentException("Project name is required.");

            if (dto.PlanStartDate == default)
                throw new ArgumentException("Planned start date is required.");

            if (dto.PlanEndDate == default)
                throw new ArgumentException("Planned end date is required.");

            if (!Enum.IsDefined(dto.Status))
                throw new ArgumentException("Select a valid project status.");

            if (dto.PlanEndDate < dto.PlanStartDate)
                throw new ArgumentException(
                    "The planned end date cannot be before the planned start date.");

            if (dto.ActualEndDate.HasValue && !dto.ActualStartDate.HasValue)
                throw new ArgumentException(
                    "An actual start date is required when an actual end date is entered.");

            if (dto.ActualStartDate.HasValue && dto.ActualEndDate.HasValue &&
                dto.ActualEndDate.Value < dto.ActualStartDate.Value)
                throw new ArgumentException(
                    "The actual end date cannot be before the actual start date.");

            if (dto.Status == ProjectStatus.Active && !dto.ActualStartDate.HasValue)
                throw new ArgumentException("An active project requires an actual start date.");

            if (dto.Status == ProjectStatus.Completed &&
                (!dto.ActualStartDate.HasValue || !dto.ActualEndDate.HasValue))
                throw new ArgumentException(
                    "A completed project requires actual start and actual end dates.");

            if (dto.Status == ProjectStatus.OnHold &&
                string.IsNullOrWhiteSpace(dto.Remark))
                throw new ArgumentException(
                    "Add a remark explaining why the project is on hold.");
        }

    }
}
