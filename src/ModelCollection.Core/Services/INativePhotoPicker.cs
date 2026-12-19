using Microsoft.AspNetCore.Components.Forms;

namespace ModelCollection.Services;

/// <summary>
/// The phone's own camera and photo gallery, registered only by the installed app. The web app leaves it
/// out and uses file inputs instead. Both return empty lists if the user cancels.
/// </summary>
public interface INativePhotoPicker
{
    Task<IReadOnlyList<IBrowserFile>> TakePhotoAsync();
    Task<IReadOnlyList<IBrowserFile>> PickPhotosAsync(int maxCount);
}

/// <summary>A photo from the native camera or gallery, held in memory, in the shape the photo service expects.</summary>
public sealed class InMemoryBrowserFile(string name, string contentType, byte[] content, DateTimeOffset lastModified) : IBrowserFile
{
    public string Name => name;
    public DateTimeOffset LastModified => lastModified;
    public long Size => content.LongLength;
    public string ContentType => contentType;

    public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
        Size > maxAllowedSize
            ? throw new IOException($"Photo is {Size:N0} bytes, more than the {maxAllowedSize:N0} allowed.")
            : new MemoryStream(content, writable: false);

    public static async Task<InMemoryBrowserFile> FromStreamAsync(string name, string contentType, Stream stream, DateTimeOffset lastModified)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return new InMemoryBrowserFile(name, contentType, buffer.ToArray(), lastModified);
    }
}
