using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using System.Security.Claims;
using System.Text.Json;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed class GitHubCopilotConnectionService(
    IDbContextFactory<ApplicationDbContext> dbContextFactory,
    IDataProtectionProvider dataProtectionProvider,
    AuthenticationStateProvider authenticationStateProvider,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<GitHubCopilotConnectionService>? logger = null)
{
    private readonly IDbContextFactory<ApplicationDbContext> _dbContextFactory = dbContextFactory;
    private readonly IDataProtectionProvider _dataProtectionProvider = dataProtectionProvider;
    private readonly AuthenticationStateProvider _authenticationStateProvider = authenticationStateProvider;
    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
    private readonly IConfiguration _configuration = configuration;
    public async Task<string> GetValidAccessTokenAsync(
        int staffId,
        CancellationToken cancellationToken = default)
    {
        await using var db =
            await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var connection = await db.GitHubCopilotConnections
            .SingleOrDefaultAsync(
                x => x.StaffId == staffId,
                cancellationToken);

        if (connection is null)
        {
            throw new AtlasReconnectRequiredException(
                "Connect your GitHub account before using the AI assistant.");
        }

        var accessTokenProtector = _dataProtectionProvider.CreateProtector(
            "ProjectLens.GitHubCopilotConnection.AccessToken.v1");

        // Refresh one minute before expiry to reduce the chance
        // of the token expiring during a Copilot request.
        if (connection.AccessTokenExpiresAtUtc.HasValue &&
            connection.AccessTokenExpiresAtUtc.Value <=
                DateTime.UtcNow.AddMinutes(1))
        {
            if (string.IsNullOrWhiteSpace(connection.ProtectedRefreshToken))
            {
                throw new AtlasReconnectRequiredException(
                    "Your GitHub refresh token is unavailable. " +
                    "Please reconnect your GitHub account.");
            }

            if (connection.RefreshTokenExpiresAtUtc.HasValue &&
                connection.RefreshTokenExpiresAtUtc.Value <= DateTime.UtcNow)
            {
                throw new AtlasReconnectRequiredException(
                    "Your GitHub refresh token has expired. " +
                    "Please reconnect your GitHub account.");
            }

            var refreshTokenProtector =
                _dataProtectionProvider.CreateProtector(
                    "ProjectLens.GitHubCopilotConnection.RefreshToken.v1");

            var refreshToken = refreshTokenProtector.Unprotect(
                connection.ProtectedRefreshToken);

            var clientId = _configuration["GitHubOAuth:ClientId"];
            var clientSecret = _configuration["GitHubOAuth:ClientSecret"];

            if (string.IsNullOrWhiteSpace(clientId) ||
                string.IsNullOrWhiteSpace(clientSecret))
            {
                throw new AtlasConfigurationException(
                    "GitHub OAuth configuration is missing.");
            }

            using var httpClient = _httpClientFactory.CreateClient(GitHubOAuthHttp.ClientName);
            using var refreshResponse = await GitHubOAuthHttp.SendAsync(httpClient, () => new HttpRequestMessage(
                HttpMethod.Post, "https://github.com/login/oauth/access_token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId, ["client_secret"] = clientSecret,
                    ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken
                })
            }, "refresh-token exchange", logger, cancellationToken);

            var responseBody = await refreshResponse.Content.ReadAsStringAsync(
                cancellationToken);

            if (!refreshResponse.IsSuccessStatusCode)
            {
                throw new AtlasReconnectRequiredException(
                    $"GitHub token refresh failed with HTTP status " +
                    $"{(int)refreshResponse.StatusCode}. Please reconnect your GitHub account.");
            }

            using var json = JsonDocument.Parse(responseBody);
            var root = json.RootElement;

            if (root.TryGetProperty("error", out _))
            {
                GitHubOAuthHttp.LogOAuthError(logger, "refresh-token exchange", root);
                throw new AtlasReconnectRequiredException(
                    "Your GitHub session could not be refreshed. " +
                    "Please reconnect your GitHub account.");
            }
            if (!root.TryGetProperty("access_token", out var accessTokenElement))
            {
                throw new AtlasReconnectRequiredException(
                    "Your GitHub session could not be refreshed. " +
                    "Please reconnect your GitHub account.");
            }

            var newAccessToken = accessTokenElement.GetString();

            if (string.IsNullOrWhiteSpace(newAccessToken))
            {
                throw new AtlasReconnectRequiredException(
                    "GitHub returned an empty access token. " +
                    "Please reconnect your GitHub account.");
            }

            // GitHub refresh tokens rotate. Store the replacement
            // refresh token returned by GitHub, not the old one.
            if (!root.TryGetProperty("refresh_token", out var refreshElement) ||
                string.IsNullOrWhiteSpace(refreshElement.GetString()))
            {
                throw new AtlasReconnectRequiredException(
                    "GitHub did not return a replacement refresh token. " +
                    "Please reconnect your GitHub account.");
            }

            var newRefreshToken = refreshElement.GetString()!;

            long? expiresInSeconds = null;
            long? refreshExpiresInSeconds = null;

            if (root.TryGetProperty("expires_in", out var expiresElement) &&
                expiresElement.TryGetInt64(out var expiresValue))
            {
                expiresInSeconds = expiresValue;
            }

            if (root.TryGetProperty(
                    "refresh_token_expires_in",
                    out var refreshExpiresElement) &&
                refreshExpiresElement.TryGetInt64(out var refreshExpiresValue))
            {
                refreshExpiresInSeconds = refreshExpiresValue;
            }

            if (expiresInSeconds is not > 0 ||
                refreshExpiresInSeconds is not > 0)
            {
                throw new AtlasReconnectRequiredException(
                    "GitHub returned invalid token expiry information. " +
                    "Please reconnect your GitHub account.");
            }

            var now = DateTime.UtcNow;

            connection.ProtectedAccessToken =
                accessTokenProtector.Protect(newAccessToken);

            connection.ProtectedRefreshToken =
                refreshTokenProtector.Protect(newRefreshToken);

            connection.AccessTokenExpiresAtUtc =
                now.AddSeconds(expiresInSeconds.Value);

            connection.RefreshTokenExpiresAtUtc =
                now.AddSeconds(refreshExpiresInSeconds.Value);

            connection.UpdatedAtUtc = now;

            await db.SaveChangesAsync(cancellationToken);

            return newAccessToken;
        }

        return accessTokenProtector.Unprotect(
            connection.ProtectedAccessToken);
    }

    public async Task<string?> GetConnectedGitHubLoginAsync()
    {
        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;

        var staffIdValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!int.TryParse(staffIdValue, out var staffId))
        {
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");
        }

        await using var db =
            await _dbContextFactory.CreateDbContextAsync();

        return await db.GitHubCopilotConnections
            .AsNoTracking()
            .Where(connection => connection.StaffId == staffId)
            .Select(connection => connection.GitHubLogin)
            .SingleOrDefaultAsync();
    }
}
