using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Options;
using System.Globalization;

namespace ProjectLens.Services;

public interface IStaffPhotoStorage
{
    Task<string> SaveAsync(IBrowserFile photo, string staffId, CancellationToken cancellationToken = default);
    void Delete(string? photoUrl);
}

public sealed class StaffPhotoStorage(IWebHostEnvironment environment, IOptions<StaffPhotoStorageOptions> options) : IStaffPhotoStorage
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

    public async Task<string> SaveAsync(IBrowserFile photo, string staffId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(staffId);
        var format = options.Value.FileNameFormat;
        if (!StaffPhotoStorageOptions.IsValidFormat(format))
            throw new InvalidOperationException("The staff photo filename format is invalid.");
        var safeStaffId = new string(staffId.Trim().Select(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_').ToArray()).Trim('_');
        if (string.IsNullOrWhiteSpace(safeStaffId) || safeStaffId.Length > 100)
            throw new ArgumentException("The staff ID cannot be used in a photo filename.", nameof(staffId));
        var bytes = await ReadValidatedAsync(photo, cancellationToken);
        var extension = AllowedTypes[photo.ContentType];

        Directory.CreateDirectory(PhotoDirectory);
        // Unique names avoid collisions and keep failed uploads from affecting existing files.
        var fileName = format.Replace("{staffId}", safeStaffId)
            .Replace("{timestamp}", DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture))
            .Replace("{uniqueId}", Guid.NewGuid().ToString("N")) + extension;
        var filePath = Path.Combine(PhotoDirectory, fileName);
        var created = false;
        try
        {
            await using var destination = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            created = true;
            await destination.WriteAsync(bytes, cancellationToken);
        }
        catch
        {
            if (created) File.Delete(filePath);
            throw;
        }
        return $"/uploads/staff/{fileName}";
    }

    public static async Task<byte[]> ReadValidatedAsync(IBrowserFile photo, CancellationToken cancellationToken = default)
    {
        if (!AllowedTypes.ContainsKey(photo.ContentType))
            throw new InvalidDataException("Choose a JPG, PNG, or WebP image.");
        if (photo.Size == 0)
            throw new InvalidDataException("The selected image is empty.");
        if (photo.Size > MaxPhotoSize)
            throw new InvalidDataException("The photo must be 5 MB or smaller.");

        await using var source = photo.OpenReadStream(MaxPhotoSize, cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxPhotoSize)
                throw new InvalidDataException("The photo must be 5 MB or smaller.");
            buffer.Write(chunk, 0, read);
        }
        var bytes = buffer.ToArray();
        var validSignature = photo.ContentType.ToLowerInvariant() switch
        {
            "image/jpeg" => bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }),
            "image/png" => bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "image/webp" => bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
        if (!validSignature) throw new InvalidDataException("The file is not a valid JPG, PNG, or WebP photo.");
        return bytes;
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
