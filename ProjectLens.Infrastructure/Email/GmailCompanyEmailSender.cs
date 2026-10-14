using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.Services;

namespace ProjectLens.Infrastructure.Email;

public sealed class GmailCompanyEmailSender(IOptions<GmailEmailOptions> options) : ICompanyEmailSender
{
    // Each delivery gets its own connection; the recovery worker can send concurrently.
    private readonly Func<SmtpClient> createClient = () => new SmtpClient { Timeout = 20_000 };

    public async Task SendAsync(string recipient, string subject, string textBody,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (!settings.Enabled || !settings.IsValid())
            throw new InvalidOperationException("Gmail email delivery is unavailable or not configured.");
        var address = CompanyEmailRules.Normalize(recipient)
            ?? throw new ArgumentException("A recipient company email is required.", nameof(recipient));
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(textBody);
        if (subject.Length > 200 || subject.Contains('\r') || subject.Contains('\n'))
            throw new ArgumentException("The email subject must be one line of at most 200 characters.", nameof(subject));
        if (textBody.Length > 10_000) throw new ArgumentException("The email body is too long.", nameof(textBody));

        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.SenderName, GmailEmailOptions.NormalizeSender(settings.SenderEmail)!));
        message.To.Add(MailboxAddress.Parse(address));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = textBody };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var client = createClient();
        // Required STARTTLS fails closed when TLS cannot be negotiated. Use default certificate validation.
        await client.ConnectAsync("smtp.gmail.com", 587, SecureSocketOptions.StartTls, timeout.Token);
        await client.AuthenticateAsync(new SaslMechanismPlain(
            GmailEmailOptions.NormalizeSender(settings.SenderEmail)!, settings.NormalizedAppPassword), timeout.Token);
        await client.SendAsync(message, timeout.Token);
        // SMTP acceptance is the delivery boundary. A failed QUIT must not discard an accepted OTP.
        try { await client.DisconnectAsync(quit: true, timeout.Token); }
        catch (Exception) { }
    }
}
