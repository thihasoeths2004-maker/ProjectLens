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


            var today = DateOnly.FromDateTime(DateTime.Today);


            // Add creator automatically
            project.Members.Add(
                new MemberAssignedProject
                {
                    StaffId = currentUserId,

                    AssignedById = currentUserId,

                    StartDate = today,
                    CreatedDate = DateTime.UtcNow
                });


            // Add selected members
            foreach (var staffId in (dto.SelectedMemberIds ?? []).Distinct())
            {
                // avoid duplicate creator
                if (staffId == currentUserId)
                    continue;


                project.Members.Add(
                    new MemberAssignedProject
                    {
                        StaffId = staffId,

                        AssignedById = currentUserId,

                        StartDate = today,
                        CreatedDate = DateTime.UtcNow
                    });
            }
            foreach (var phaseId in (dto.SelectedPhaseIds ?? []).Distinct())
            {
                project.Phases.Add(
                    new ProjectPhase
                    {
                        PhaseMasterId = phaseId
                    });
            }
            // The repository saves the complete graph in one transaction.
            await _repository.AddAsync(project);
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

            project.Name = dto.Name;
            project.PlanStartDate = dto.PlanStartDate;
            project.PlanEndDate = dto.PlanEndDate;
            project.IsActive = IsExecutionStatus(dto.Status);
            project.Status = dto.Status;
            project.ActualStartDate = dto.ActualStartDate;
            project.ActualEndDate = dto.ActualEndDate;
            project.Remark = NormalizeRemark(dto.Remark);

            await _repository.UpdateWithAssignmentsAsync(project,
                (dto.SelectedMemberIds ?? []).Distinct().ToArray(),
                (dto.SelectedPhaseIds ?? []).Distinct().ToArray(), currentUserId);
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
