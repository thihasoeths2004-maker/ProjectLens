using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services;

public interface IProjectLifecycleService
{
    Task<ProjectLifecycleDto> GetAsync(int projectId);
    Task ApplyAsync(int projectId, ProjectLifecycleAction action, string confirmationName);
}
