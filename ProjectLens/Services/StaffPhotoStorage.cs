using Microsoft.AspNetCore.Components.Forms;

namespace ProjectLens.Services;

public interface IStaffPhotoStorage
{
    Task<string> SaveAsync(IBrowserFile photo, CancellationToken cancellationToken = default);
    void Delete(string? photoUrl);
}

public sealed class StaffPhotoStorage(IWebHostEnvironment environment) : IStaffPhotoStorage
{
    public const long MaxPhotoSize = 5 * 1024 * 1024;
    private static readonly IReadOnlyDictionary<string, string> AllowedTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = ".jpg",
            ["image/png"] = ".png",
            ["image/webp"] = ".webp"
        };

    private string PhotoDirectory => Path.Combine(environment.WebRootPath, "uploads", "staff");

    public async Task<string> SaveAsync(IBrowserFile photo, CancellationToken cancellationToken = default)
    {
        if (!AllowedTypes.TryGetValue(photo.ContentType, out var extension))
            throw new InvalidDataException("Choose a JPG, PNG, or WebP image.");
        if (photo.Size == 0)
            throw new InvalidDataException("The selected image is empty.");
        if (photo.Size > MaxPhotoSize)
            throw new InvalidDataException("The photo must be 5 MB or smaller.");

        Directory.CreateDirectory(PhotoDirectory);
        var originalName = Path.GetFileNameWithoutExtension(photo.Name);
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var safeName = new string(originalName
            .Select(character => invalidCharacters.Contains(character) ? '_' : character)
            .ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "staff-photo";

        var fileName = $"{safeName}{extension}";
        var filePath = Path.Combine(PhotoDirectory, fileName);
        for (var suffix = 2; File.Exists(filePath); suffix++)
        {
            fileName = $"{safeName}-{suffix}{extension}";
            filePath = Path.Combine(PhotoDirectory, fileName);
        }
        await using var source = photo.OpenReadStream(MaxPhotoSize, cancellationToken);
        await using var destination = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        await source.CopyToAsync(destination, cancellationToken);
        return $"/uploads/staff/{fileName}";
    }

    public void Delete(string? photoUrl)
    {
        if (string.IsNullOrWhiteSpace(photoUrl) ||
            !photoUrl.StartsWith("/uploads/staff/", StringComparison.OrdinalIgnoreCase))
            return;

        var fileName = Path.GetFileName(photoUrl);
        var directory = Path.GetFullPath(PhotoDirectory);
        var filePath = Path.GetFullPath(Path.Combine(directory, fileName));
        if (!filePath.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return;
        if (File.Exists(filePath)) File.Delete(filePath);
    }
}
