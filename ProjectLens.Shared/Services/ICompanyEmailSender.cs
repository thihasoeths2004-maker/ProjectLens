namespace ProjectLens.Shared.Services;

public interface ICompanyEmailSender
{
    // Completion means the mail service accepted the message, not that it reached the inbox.
    Task SendAsync(string recipient, string subject, string textBody, CancellationToken cancellationToken = default);
}
