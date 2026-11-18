using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Security;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Services;

public enum ProfilePasswordResult { Success, Unauthorized, InvalidCurrentInput, InvalidNewPassword, ConfirmationMismatch, Unchanged, IncorrectCurrentPassword, Conflict }

public sealed record ProfilePasswordInput(string CurrentPassword, string NewPassword, string ConfirmPassword);
public sealed record PendingBootstrapPassword(int StaffId, string Hash);

public interface IStaffProfilePasswordRepository
{
    Task<string?> GetHashAsync(int staffId, CancellationToken cancellationToken = default);
    Task<PendingBootstrapPassword?> GetPendingBootstrapPasswordAsync(CancellationToken cancellationToken = default);
    Task<bool> TryUpdateAsync(int staffId, string expectedHash, string newHash, bool mustChangePassword,
        CancellationToken cancellationToken = default);
}

public sealed class StaffProfilePasswordRepository(IDbContextFactory<ApplicationDbContext> contextFactory, TimeProvider clock) : IStaffProfilePasswordRepository
{
    public async Task<string?> GetHashAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId && !staff.MustChangePassword)
            .Select(staff => staff.Password).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<PendingBootstrapPassword?> GetPendingBootstrapPasswordAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await BootstrapAdministrator.Account(db).AsNoTracking().Where(staff => staff.MustChangePassword)
            .Select(staff => new PendingBootstrapPassword(staff.Id, staff.Password)).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TryUpdateAsync(int staffId, string expectedHash, string newHash, bool mustChangePassword,
        CancellationToken cancellationToken = default)
    {
        await using var strategyDb = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var changed = await db.Staffs.Where(staff => staff.Id == staffId && staff.MustChangePassword == mustChangePassword &&
                    EF.Functions.Collate(staff.Password, "Latin1_General_100_BIN2") == expectedHash)
                .ExecuteUpdateAsync(setters => setters.SetProperty(staff => staff.Password, newHash)
                    .SetProperty(staff => staff.MustChangePassword, false)
                    .SetProperty(staff => staff.AuthenticationVersion, staff => staff.AuthenticationVersion + 1), cancellationToken);
            if (changed == 1)
            {
                var now = clock.GetUtcNow();
                await db.PasswordRecoverySessions.Where(x => x.StaffId == staffId && x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.InvalidatedAtUtc, now)
                        .SetProperty(x => x.OtpDigest, (string?)null).SetProperty(x => x.ResetTokenDigest, (string?)null), cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return true;
            }
            // A transient failure can replay an already committed update. This invocation's salted hash is unique.
            var savedHash = await db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId)
                .Select(staff => staff.Password).SingleOrDefaultAsync(cancellationToken);
            return string.Equals(savedHash, newHash, StringComparison.Ordinal);
        });
    }
}

public interface IStaffProfilePasswordService
{
    Task<ProfilePasswordResult> ChangeCurrentAsync(ClaimsPrincipal user, ProfilePasswordInput input,
        CancellationToken cancellationToken = default);
    Task<ProfilePasswordResult> ChangeBootstrapAsync(ProfilePasswordInput input, CancellationToken cancellationToken = default);
}

public sealed class StaffProfilePasswordService(IStaffProfilePasswordRepository repository) : IStaffProfilePasswordService
{
    public const int MinimumLength = StaffPasswordRules.MinimumLength;
    public const int BootstrapNewPasswordMinimumLength = 6;
    public const int MaximumLength = StaffPasswordRules.MaximumLength;
    public const int MaximumCurrentLength = 1024;

    public async Task<ProfilePasswordResult> ChangeCurrentAsync(ClaimsPrincipal user, ProfilePasswordInput input,
        CancellationToken cancellationToken = default)
    {
        if (user.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var staffId) || staffId <= 0)
            return ProfilePasswordResult.Unauthorized;

        var validation = Validate(input, MinimumLength);
        if (validation is not null) return validation.Value;

        var hash = await repository.GetHashAsync(staffId, cancellationToken);
        return await ChangeAsync(staffId, hash, input, false, cancellationToken);
    }

    public async Task<ProfilePasswordResult> ChangeBootstrapAsync(ProfilePasswordInput input, CancellationToken cancellationToken = default)
    {
        var validation = Validate(input, BootstrapNewPasswordMinimumLength);
        if (validation is not null) return validation.Value;

        var pending = await repository.GetPendingBootstrapPasswordAsync(cancellationToken);
        if (pending is null) return ProfilePasswordResult.IncorrectCurrentPassword;

        return await ChangeAsync(pending.StaffId, pending.Hash, input, true, cancellationToken);
    }

    private static ProfilePasswordResult? Validate(ProfilePasswordInput input, int minimumLength)
    {
        if (string.IsNullOrWhiteSpace(input.CurrentPassword) || input.CurrentPassword.Length > MaximumCurrentLength)
            return ProfilePasswordResult.InvalidCurrentInput;
        if (!StaffPasswordRules.IsValid(input.NewPassword) || input.NewPassword.EnumerateRunes().Count() < minimumLength)
            return ProfilePasswordResult.InvalidNewPassword;
        if (!string.Equals(input.NewPassword, input.ConfirmPassword, StringComparison.Ordinal))
            return ProfilePasswordResult.ConfirmationMismatch;
        if (string.Equals(input.NewPassword, input.CurrentPassword, StringComparison.Ordinal))
            return ProfilePasswordResult.Unchanged;
        return null;
    }

    private async Task<ProfilePasswordResult> ChangeAsync(int staffId, string? hash, ProfilePasswordInput input,
        bool mustChangePassword, CancellationToken cancellationToken)
    {
        if (hash is null || !StaffPasswordHasher.Verify(input.CurrentPassword, hash))
            return ProfilePasswordResult.IncorrectCurrentPassword;
        var newHash = StaffPasswordHasher.Hash(input.NewPassword);
        return await repository.TryUpdateAsync(staffId, hash, newHash, mustChangePassword, cancellationToken)
            ? ProfilePasswordResult.Success : ProfilePasswordResult.Conflict;
    }
}
