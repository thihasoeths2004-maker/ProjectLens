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

        private ClaimsPrincipal? HttpUser =>
            _httpContextAccessor.HttpContext?.User;

        private async Task<ClaimsPrincipal> GetUserAsync()
        {
            // Request-bound services, including the startup database initializer,
            // have an HttpContext but no Razor component authentication scope.
            var httpUser = HttpUser;
            if (httpUser?.Identity?.IsAuthenticated == true)
            {
                return httpUser;
            }

            // Interactive Razor components obtain their user from the cascading
            // authentication state provider. This provider is unavailable during
            // application startup and other non-component scopes, so treat those
            // calls as anonymous instead of throwing from the interceptor.
            try
            {
                var authenticationState =
                    await _authenticationStateProvider
                        .GetAuthenticationStateAsync();

                return authenticationState.User;
            }
            catch (InvalidOperationException ex) when (
                ex.Message.Contains(
                    "outside of the DI scope for a Razor component",
                    StringComparison.Ordinal))
            {
                return httpUser ?? new ClaimsPrincipal(new ClaimsIdentity());
            }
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
