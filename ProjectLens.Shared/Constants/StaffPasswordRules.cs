using System.Text;

namespace ProjectLens.Shared.Constants;

public static class StaffPasswordRules
{
    public const int MinimumLength = 5;
    public const int MaximumLength = 128;

    public static bool IsValid(string? password) => !string.IsNullOrWhiteSpace(password) &&
        password.Length <= MaximumLength && password.EnumerateRunes().Count() >= MinimumLength;
}
