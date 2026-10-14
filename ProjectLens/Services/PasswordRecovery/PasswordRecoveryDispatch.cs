using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.Services;

namespace ProjectLens.Services.PasswordRecovery;

public sealed record RecoveryMail(string Email, string Subject, string Body,
    RecoveryDelivery? Delivery = null, string? EmailDigest = null, string? OtpDigest = null);

public sealed class PasswordRecoveryDispatch
{
    private readonly Channel<RecoveryMail> channel = Channel.CreateBounded<RecoveryMail>(new BoundedChannelOptions(100)
    {
        FullMode = BoundedChannelFullMode.Wait, SingleWriter = false, SingleReader = false
    });

    public bool TryEnqueue(RecoveryMail mail) => channel.Writer.TryWrite(mail);
    public IAsyncEnumerable<RecoveryMail> ReadAsync(CancellationToken cancellationToken) => channel.Reader.ReadAllAsync(cancellationToken);
}

public sealed class PasswordRecoveryDeliveryWorker(PasswordRecoveryDispatch queue, IServiceScopeFactory scopes,
    ILogger<PasswordRecoveryDeliveryWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(DeliverAsync(stoppingToken), DeliverAsync(stoppingToken));

    private async Task DeliverAsync(CancellationToken stoppingToken)
    {
        await foreach (var mail in queue.ReadAsync(stoppingToken))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                using var scope = scopes.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<PasswordRecoveryStore>();
                if (mail.Delivery is not null && !await store.CanDeliverAsync(mail.Delivery, timeout.Token)) continue;
                await scope.ServiceProvider.GetRequiredService<ICompanyEmailSender>()
                    .SendAsync(mail.Email, mail.Subject, mail.Body, timeout.Token);
                if (mail.Delivery is not null)
                    await store.CompleteDeliveryAsync(mail.Delivery, mail.EmailDigest!, mail.OtpDigest!, timeout.Token);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception)
            {
                // Provider exceptions can contain addresses or request bodies. Never log them or the OTP.
                // A failed/uncertain send leaves its OTP inactive and still spends the send budget.
                logger.LogWarning("A recovery email could not be completed. Delivery operation: {OperationId}", mail.Delivery?.IssueId);
            }
        }
    }
}

public sealed class PasswordRecoveryCleanupWorker(IServiceScopeFactory scopes,
    TimeProvider clock, ILogger<PasswordRecoveryCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // The database factory and its audit interceptor belong to this cleanup scope.
                await using var scope = scopes.CreateAsyncScope();
                var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
                await using var db = await factory.CreateDbContextAsync(stoppingToken);
                var cutoff = clock.GetUtcNow() - TimeSpan.FromDays(1);
                await db.PasswordRecoverySessions.Where(x => x.SessionExpiresAtUtc < cutoff).ExecuteDeleteAsync(stoppingToken);
                await db.PasswordRecoveryRateLimits.Where(x => x.WindowStartedAtUtc < cutoff).ExecuteDeleteAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { logger.LogWarning("Expired password recovery data could not be removed."); }
        }
    }
}
