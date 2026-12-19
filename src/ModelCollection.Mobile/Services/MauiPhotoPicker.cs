using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
using ModelCollection.Services;

namespace ModelCollection.Mobile.Services;

/// <summary>The phone's own camera and gallery. Photos are shrunk a little here, then compressed as usual by the photo service.</summary>
public sealed class MauiPhotoPicker(ILogger<MauiPhotoPicker> logger) : INativePhotoPicker
{
    private static MediaPickerOptions Options(int limit) => new()
    {
        SelectionLimit = limit,
        MaximumWidth = 2400,
        MaximumHeight = 2400,
        CompressionQuality = 90,
        RotateImage = true,
    };

    public async Task<IReadOnlyList<IBrowserFile>> TakePhotoAsync()
    {
        try
        {
            if (!MediaPicker.Default.IsCaptureSupported)
            {
                return [];
            }

            var photo = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.CapturePhotoAsync(Options(1)));
            return photo is null ? [] : [await ToFileAsync(photo)];
        }
        catch (Exception ex) when (ex is PermissionException or FeatureNotSupportedException or OperationCanceledException)
        {
            logger.LogWarning(ex, "Camera not available");
            return [];
        }
    }

    public async Task<IReadOnlyList<IBrowserFile>> PickPhotosAsync(int maxCount)
    {
        try
        {
            var photos = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.PickPhotosAsync(Options(maxCount)));
            var files = new List<IBrowserFile>();
            foreach (var photo in (photos ?? []).Take(maxCount))
            {
                files.Add(await ToFileAsync(photo));
            }

            return files;
        }
        catch (Exception ex) when (ex is PermissionException or FeatureNotSupportedException or OperationCanceledException)
        {
            logger.LogWarning(ex, "Gallery not available");
            return [];
        }
    }

    private static async Task<IBrowserFile> ToFileAsync(FileResult photo)
    {
        await using var stream = await photo.OpenReadAsync();
        return await InMemoryBrowserFile.FromStreamAsync(
            photo.FileName, photo.ContentType ?? "image/jpeg", stream, DateTimeOffset.Now);
    }
}
