using System.Text.RegularExpressions;

namespace ProjectLens.Shared.Constants;

public static class WBSAssigneeEligibility
{
    public const string NormalizedAdministratorRoleName = "ADMINISTRATOR";

    private static readonly Regex AdminStaffIdPattern = new(@"\AAdmin[0-9]+\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool IsEligible(string? staffId, bool hasAdministratorRole) =>
        !hasAdministratorRole && !AdminStaffIdPattern.IsMatch(staffId?.Trim() ?? string.Empty);
}
