using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services
{
    public class SystemSettingService : ISystemSettingService
    {
        private readonly ISystemSettingRepository _repository;
        private readonly ITaskAuthorization _authorization;
        private readonly ICurrentUserService _currentUser;
        private readonly IPermissionService _permissions;

        public SystemSettingService(
            ISystemSettingRepository repository, ITaskAuthorization authorization,
            ICurrentUserService currentUser, IPermissionService permissions)
        {
            _repository = repository;
            _authorization = authorization;
            _currentUser = currentUser;
            _permissions = permissions;
        }

        public async Task<decimal> GetWorkingHoursPerDayAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            var value = (await _repository.GetByProjectIdAsync(projectId))?.Value ?? ProjectWorkingHours.Default;
            if (ProjectWorkingHours.Validate(value) is { } error) throw new InvalidOperationException(error);
            return value;
        }

        public async Task<bool> CanEditAsync(int projectId)
        {
            await _authorization.EnsurePermissionAsync(projectId, "tasks.view");
            var staffId = await _currentUser.GetUserIdAsync();
            var teamId = await _repository.GetProjectTeamIdAsync(projectId);
            return staffId is > 0 && teamId is > 0 &&
                await _permissions.HasProjectPermissionAsync(staffId.Value, "projects.manage", projectId);
        }

        public async Task SetWorkingHoursPerDayAsync(int projectId, decimal value)
        {
            if (!await CanEditAsync(projectId)) throw new UnauthorizedAccessException("Managing this project's settings requires Manage projects permission.");
            if (ProjectWorkingHours.Validate(value) is { } error) throw new ArgumentException(error, nameof(value));
            await _repository.SetValueAsync(projectId, value);
        }
    }
}
