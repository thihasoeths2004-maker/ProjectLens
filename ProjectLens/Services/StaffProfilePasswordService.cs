using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Infrastructure.Security;

namespace ProjectLens.Services;

public enum ProfilePasswordResult { Success, Unauthorized, InvalidCurrentInput, InvalidNewPassword, ConfirmationMismatch, Unchanged, IncorrectCurrentPassword, Conflict }

public sealed record ProfilePasswordInput(string CurrentPassword, string NewPassword, string ConfirmPassword);

public interface IStaffProfilePasswordRepository
{
    Task<string?> GetHashAsync(int staffId, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateAsync(int staffId, string expectedHash, string newHash, CancellationToken cancellationToken = default);
}

public sealed class StaffProfilePasswordRepository(IDbContextFactory<ApplicationDbContext> contextFactory) : IStaffProfilePasswordRepository
{
    public async Task<string?> GetHashAsync(int staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId)
            .Select(staff => staff.Password).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TryUpdateAsync(int staffId, string expectedHash, string newHash, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var changed = await db.Staffs.Where(staff => staff.Id == staffId &&
                EF.Functions.Collate(staff.Password, "Latin1_General_100_BIN2") == expectedHash)
            .ExecuteUpdateAsync(setters => setters.SetProperty(staff => staff.Password, newHash), cancellationToken);
        if (changed == 1) return true;
        // A transient failure can replay an already committed update. This invocation's salted hash is unique.
        var savedHash = await db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId)
            .Select(staff => staff.Password).SingleOrDefaultAsync(cancellationToken);
        return string.Equals(savedHash, newHash, StringComparison.Ordinal);
    }
}

public interface IStaffProfilePasswordService
{
    Task<ProfilePasswordResult> ChangeCurrentAsync(ClaimsPrincipal user, ProfilePasswordInput input,
        CancellationToken cancellationToken = default);
}

public sealed class StaffProfilePasswordService(IStaffProfilePasswordRepository repository) : IStaffProfilePasswordService
{
    public const int MinimumLength = 4;
    public const int MaximumLength = 128;
    public const int MaximumCurrentLength = 1024;

    public async Task<ProfilePasswordResult> ChangeCurrentAsync(ClaimsPrincipal user, ProfilePasswordInput input,
        CancellationToken cancellationToken = default)
    {
        if (user.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var staffId) || staffId <= 0)
            return ProfilePasswordResult.Unauthorized;
        if (string.IsNullOrWhiteSpace(input.CurrentPassword) || input.CurrentPassword.Length > MaximumCurrentLength)
            return ProfilePasswordResult.InvalidCurrentInput;
        if (string.IsNullOrWhiteSpace(input.NewPassword) || input.NewPassword.Length > MaximumLength ||
            input.NewPassword.EnumerateRunes().Count() < MinimumLength)
            return ProfilePasswordResult.InvalidNewPassword;
        if (!string.Equals(input.NewPassword, input.ConfirmPassword, StringComparison.Ordinal))
            return ProfilePasswordResult.ConfirmationMismatch;
        if (string.Equals(input.NewPassword, input.CurrentPassword, StringComparison.Ordinal))
            return ProfilePasswordResult.Unchanged;

        var hash = await repository.GetHashAsync(staffId, cancellationToken);
        if (hash is null || !StaffPasswordHasher.Verify(input.CurrentPassword, hash))
            return ProfilePasswordResult.IncorrectCurrentPassword;
        var newHash = StaffPasswordHasher.Hash(input.NewPassword);
        return await repository.TryUpdateAsync(staffId, hash, newHash, cancellationToken)
            ? ProfilePasswordResult.Success : ProfilePasswordResult.Conflict;
    }
}
