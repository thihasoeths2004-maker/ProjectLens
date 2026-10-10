using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;

namespace ProjectLens.Services;

public interface IStaffProfilePhotoService
{
    Task<string?> UpdateCurrentAsync(IBrowserFile? photo, bool removePhoto,
        CancellationToken cancellationToken = default);
}

public sealed record ProfilePhotoSnapshot(string StaffId, string? PhotoUrl);

public interface IStaffProfilePhotoRepository
{
    Task<ProfilePhotoSnapshot?> GetAsync(int staffId, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(int staffId, string? previousUrl, string? newUrl, CancellationToken cancellationToken);
    Task<bool> IsReferencedAsync(string photoUrl);
}

public sealed class StaffProfilePhotoRepository(IDbContextFactory<ApplicationDbContext> contextFactory)
    : IStaffProfilePhotoRepository
{
    public async Task<ProfilePhotoSnapshot?> GetAsync(int staffId, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Staffs.AsNoTracking().Where(staff => staff.Id == staffId)
            .Select(staff => new ProfilePhotoSnapshot(staff.StaffId, staff.PhotoUrl)).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TryUpdateAsync(int staffId, string? previousUrl, string? newUrl,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        // Match the previous photo so simultaneous edits cannot silently overwrite each other.
        // Only PhotoUrl is writable through this operation.
        return await db.Staffs.Where(staff => staff.Id == staffId && staff.PhotoUrl == previousUrl)
            .ExecuteUpdateAsync(setters => setters.SetProperty(staff => staff.PhotoUrl, newUrl), cancellationToken) == 1;
    }

    public async Task<bool> IsReferencedAsync(string photoUrl)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        return await db.Staffs.AsNoTracking().AnyAsync(staff => staff.PhotoUrl == photoUrl);
    }
}

public sealed class StaffProfilePhotoService(
    AuthenticationStateProvider authenticationStateProvider,
    IStaffProfilePhotoRepository repository,
    IStaffPhotoStorage storage,
    ILogger<StaffProfilePhotoService> logger) : IStaffProfilePhotoService
{
    public async Task<string?> UpdateCurrentAsync(IBrowserFile? photo, bool removePhoto,
        CancellationToken cancellationToken = default)
    {
        var user = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (user.Identity?.IsAuthenticated != true ||
            !int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var staffId) || staffId <= 0)
            throw new UnauthorizedAccessException("Sign in again before changing your photo.");
        if ((photo is null && !removePhoto) || (photo is not null && removePhoto))
            throw new ArgumentException("Select a photo or choose to remove your existing photo.");

        var previous = await repository.GetAsync(staffId, cancellationToken)
            ?? throw new InvalidOperationException("Your staff record is unavailable. Contact your administrator.");
        string? newUrl = null;
        try
        {
            if (photo is not null) newUrl = await storage.SaveAsync(photo, previous.StaffId, cancellationToken);
            if (!await repository.TryUpdateAsync(staffId, previous.PhotoUrl, newUrl, cancellationToken))
                throw new InvalidOperationException("Your profile photo changed while saving. Refresh your profile and try again.");
        }
        catch
        {
            // A database failure can occur after a commit. Never delete a file still referenced by staff.
            await DeleteIfUnusedAsync(newUrl);
            throw;
        }

        if (previous.PhotoUrl != newUrl) await DeleteIfUnusedAsync(previous.PhotoUrl);
        return newUrl;
    }

    private async Task DeleteIfUnusedAsync(string? photoUrl)
    {
        if (string.IsNullOrWhiteSpace(photoUrl)) return;
        try
        {
            if (!await repository.IsReferencedAsync(photoUrl)) storage.Delete(photoUrl);
        }
        catch (Exception ex)
        {
            // Cleanup is best effort; a saved photo remains successful if the old file cannot be removed.
            logger.LogWarning(ex, "Could not clean up an unused staff profile photo");
        }
    }
}
