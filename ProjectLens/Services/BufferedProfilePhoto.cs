using Microsoft.AspNetCore.Components.Forms;

namespace ProjectLens.Services;

// Preserve the selected draft independently of the InputFile element and later selections.
public sealed class BufferedProfilePhoto(IBrowserFile original, byte[] bytes) : IBrowserFile
{
    public string Name { get; } = original.Name;
    public DateTimeOffset LastModified { get; } = original.LastModified;
    public long Size => bytes.LongLength;
    public string ContentType { get; } = original.ContentType;

    public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Size > maxAllowedSize) throw new InvalidDataException("The photo must be 5 MB or smaller.");
        return new MemoryStream(bytes, writable: false);
    }
}
