using System.Net.Mail;

namespace ProjectLens.Infrastructure.Email;

public sealed class GmailEmailOptions
{
    public const string SectionName = "GmailEmail";
    public bool Enabled { get; set; }
    public string? SenderEmail { get; set; }
    public string SenderName { get; set; } = "ProjectLens | Dirace Technology";
    // Supply from the host's secret store. This is an app password, not the Google account password.
    public string? AppPassword { get; set; }

    public string NormalizedAppPassword => (AppPassword ?? "").Replace(" ", "", StringComparison.Ordinal);

    public static string? NormalizeSender(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 254 || !MailAddress.TryCreate(text, out var address) ||
            !string.Equals(text, address.Address, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(address.Host, "gmail.com", StringComparison.OrdinalIgnoreCase) ||
            address.User.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.')) return null;
        return address.Address.ToLowerInvariant();
    }

    public bool IsValid() => !Enabled || NormalizeSender(SenderEmail) is not null &&
        !string.IsNullOrWhiteSpace(SenderName) && SenderName.Length <= 100 &&
        !SenderName.Contains('\r') && !SenderName.Contains('\n') &&
        NormalizedAppPassword is { Length: 16 } password && password.All(char.IsAsciiLetterOrDigit);
}
