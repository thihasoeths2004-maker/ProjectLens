using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using ProjectLens.Application.Interfaces.Services;

namespace ProjectLens.Services
{
    public class CurrentUserService : ICurrentUserService
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public CurrentUserService(
            IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        private ClaimsPrincipal? User =>
            _httpContextAccessor.HttpContext?.User;

        public Task<int?> GetUserIdAsync()
        {
            var value = User?
                .FindFirst(ClaimTypes.NameIdentifier)?
                .Value;

            int? result = int.TryParse(value, out var id)
                ? id
                : null;

            return Task.FromResult(result);
        }

        public Task<int?> GetTeamIdAsync()
        {
            var value = User?
                .FindFirst("team_id")?
                .Value;

            int? result = int.TryParse(value, out var id)
                ? id
                : null;

            return Task.FromResult(result);
        }

        public Task<string?> GetNameAsync()
        {
            return Task.FromResult(
                User?.FindFirst(ClaimTypes.Name)?.Value);
        }

        public Task<string?> GetStaffIdAsync()
        {
            return Task.FromResult(
                User?.FindFirst("staff_id")?.Value);
        }

        public Task<string?> GetRoleAsync()
        {
            return Task.FromResult(
                User?.FindFirst(ClaimTypes.Role)?.Value);
        }

        public Task<bool> IsAuthenticatedAsync()
        {
            return Task.FromResult(
                User?.Identity?.IsAuthenticated == true);
        }
    }
}