using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface IProjectService
    {
        Task<IEnumerable<ProjectResponseDto>> GetAllProjectsAsync();

        Task<ProjectResponseDto?> GetProjectByIdAsync(int id);

        Task CreateProjectAsync(
            ProjectSaveRequestDto dto,
            int currentUserId);

        Task UpdateProjectAsync(
            int id,
            ProjectSaveRequestDto dto,
            int currentUserId);
        Task<IEnumerable<ProjectResponseDto>> GetProjectsByTeamIdAsync(int teamId);
        Task<List<int>> GetAssignedMemberIdsAsync(int projectId);
        Task<List<int>> GetAssignedPhaseIdsAsync(int projectId);

        Task<IEnumerable<ProjectResponseDto>> GetProjectsByStaffIdAsync(int staffId);
    }
}
