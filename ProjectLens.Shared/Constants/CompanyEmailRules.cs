using System.Net.Mail;

namespace ProjectLens.Shared.Constants;

public static class CompanyEmailRules
{
    public const string Domain = "diracetechnology.com";
    public const int MaximumLength = 254;
    public const string ValidationMessage = "Enter a company email ending in @diracetechnology.com.";

    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var value = input.Trim();
        if (value.Length > MaximumLength || value.Any(c => char.IsWhiteSpace(c) || c > 127) ||
            !MailAddress.TryCreate(value, out var address) || address.DisplayName.Length != 0 ||
            !string.Equals(address.Address, value, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(address.Host, Domain, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(ValidationMessage, nameof(input));

        return address.Address.ToLowerInvariant();
    }
}
