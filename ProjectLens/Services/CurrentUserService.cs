using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using ProjectLens.Shared.Services;

namespace ProjectLens.Services
{
    public class CurrentUserService : ICurrentUserService
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly AuthenticationStateProvider _authenticationStateProvider;

        public CurrentUserService(
            IHttpContextAccessor httpContextAccessor,
            AuthenticationStateProvider authenticationStateProvider)
        {
            _httpContextAccessor = httpContextAccessor;
            _authenticationStateProvider = authenticationStateProvider;
        }

        private async Task<ClaimsPrincipal> GetUserAsync()
        {
            // Anonymous HTTP requests (including password recovery) have a valid user too.
            if (_httpContextAccessor.HttpContext is { } context)
            {
                return context.User;
            }

            // Background scopes have no component authentication state to query.
            if (_authenticationStateProvider is not StaffRevalidatingAuthenticationStateProvider
                { IsAuthenticationStateInitialized: true })
            {
                return new ClaimsPrincipal(new ClaimsIdentity());
            }

            // The initialized Blazor circuit supplies the user for interactive operations.
            var authenticationState =
                await _authenticationStateProvider
                    .GetAuthenticationStateAsync();

            return authenticationState.User;
        }

        public async Task<int?> GetUserIdAsync()
        {
            var user = await GetUserAsync();

            var value = user
                .FindFirst(ClaimTypes.NameIdentifier)?
                .Value;

            return int.TryParse(value, out var id)
                ? id
                : null;
        }

        public async Task<int?> GetTeamIdAsync()
        {
            var user = await GetUserAsync();

            var value = user
                .FindFirst("team_id")?
                .Value;

            return int.TryParse(value, out var id)
                ? id
                : null;
        }

        public async Task<string?> GetNameAsync()
        {
            var user = await GetUserAsync();

            return user
                .FindFirst(ClaimTypes.Name)?
                .Value;
        }

        public async Task<string?> GetStaffIdAsync()
        {
            var user = await GetUserAsync();

            return user
                .FindFirst("staff_id")?
                .Value;
        }

        public async Task<string?> GetRoleAsync()
        {
            var user = await GetUserAsync();

            return user
                .FindFirst(ClaimTypes.Role)?
                .Value;
        }

        public async Task<bool> IsAuthenticatedAsync()
        {
            var user = await GetUserAsync();

            return user.Identity?.IsAuthenticated == true;
        }
    }
}
