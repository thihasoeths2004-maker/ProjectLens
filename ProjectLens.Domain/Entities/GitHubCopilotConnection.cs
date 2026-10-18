
namespace ProjectLens.Domain.Entities
{
    public class GitHubCopilotConnection
    {
        public int Id { get; set; }

        // The ProjectLens staff account that owns this connection.
        public int StaffId { get; set; }

        // GitHub account details.
        public string GitHubLogin { get; set; } = string.Empty;

        // Encrypted with ASP.NET Core Data Protection.
        // Never store raw GitHub tokens here.
        public string ProtectedAccessToken { get; set; } = string.Empty;

        // Encrypted refresh token. Null if GitHub does not issue one.
        public string? ProtectedRefreshToken { get; set; }

        // UTC time when the access token expires. Null if it does not expire.
        public DateTime? AccessTokenExpiresAtUtc { get; set; }

        // UTC time when the refresh token expires. Null if not applicable.
        public DateTime? RefreshTokenExpiresAtUtc { get; set; }

        public DateTime ConnectedAtUtc { get; set; }

        public DateTime UpdatedAtUtc { get; set; }

        public Staff Staff { get; set; } = null!;
    }
}