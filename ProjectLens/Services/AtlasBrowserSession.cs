using System.Security.Claims;

namespace ProjectLens.Services;

public static class AtlasBrowserSession
{
    public const string ClaimName = "atlas_session";

    public static string? StorageKey(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) || id <= 0) return null;
        var login = user.FindFirstValue(ClaimName);
        var stamp = Guid.TryParse(login, out var parsed) ? parsed.ToString("N")
            : "legacy-" + (user.FindFirstValue(StaffAuthenticationVersion.ClaimName) ?? "0");
        return $"projectlens.atlas.v1:{id}:{stamp}";
    }
}
