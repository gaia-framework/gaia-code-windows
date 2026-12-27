using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace GaiaCode.Services.Media;

internal static class AttachmentSources
{
    private static readonly Dictionary<string, string> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav",
        [".m4a"] = "audio/mp4",
        [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg",
        [".opus"] = "audio/ogg",
        [".weba"] = "audio/webm",
        [".webm"] = "audio/webm",
        [".mp4"] = "video/mp4"
    };

    internal static async Task<PromptAttachment[]> PickAsync(Microsoft.UI.Xaml.Window window, string[] kinds)
    {
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        foreach (var (extension, mime) in Formats)
            if (kinds.Contains(mime.Split('/')[0]))
                picker.FileTypeFilter.Add(extension);

        return await FromFilesAsync(await picker.PickMultipleFilesAsync());
    }

    internal static async Task<PromptAttachment[]> FromFilesAsync(IReadOnlyList<IStorageItem> selected)
    {
        if (selected.Count > CodeAttachment.CountLimit)
            throw new InvalidDataException($"Choose up to {CodeAttachment.CountLimit} files.");

        var batch = new List<PromptAttachment>();
        foreach (var item in selected)
        {
            if (item is not StorageFile file || !Formats.TryGetValue(file.FileType, out var type))
                throw new InvalidDataException(PromptAttachments.SupportedFormats);

            if (type == "audio/webm" && (await file.Properties.GetVideoPropertiesAsync()).Width > 0)
                throw new InvalidDataException("WebM is supported for audio only. Choose an MP4 file for video.");

            var info = await file.GetBasicPropertiesAsync();
            var source = new CodeAttachment(Guid.NewGuid(), file.Name.Trim(), type, (int)Math.Min(info.Size, int.MaxValue));
            batch.Add(new(source, async cancellation =>
            {
                var current = await file.GetBasicPropertiesAsync().AsTask(cancellation);
                if (current.DateModified != info.DateModified || current.Size != info.Size)
                    throw new InvalidDataException("The selected file changed. Remove it and attach it again.");

                var stream = await file.OpenReadAsync().AsTask(cancellation);
                return stream.AsStreamForRead();
            }));
        }

        return batch.ToArray();
    }

    internal static async Task<PromptAttachment[]> PasteAsync(DataPackageView content)
    {
        if (content.Contains(StandardDataFormats.StorageItems))
            return await FromFilesAsync(await content.GetStorageItemsAsync());

        var reference = await content.GetBitmapAsync();
        using var source = await reference.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(source);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > 32_000_000)
            throw new InvalidDataException("This clipboard image is too large to paste. Attach the saved image instead.");

        // A Windows clipboard bitmap may be DIB, JPEG or PNG. Normalize to an actual PNG before upload.
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        using var encoded = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, encoded);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        if (encoded.Size > 20 * 1024 * 1024)
            throw new InvalidDataException("Choose an image up to 20 MB.");

        encoded.Seek(0);
        var bytes = new byte[(int)encoded.Size];
        using var stream = encoded.AsStreamForRead();
        await stream.ReadExactlyAsync(bytes);
        var file = new CodeAttachment(Guid.NewGuid(), "Pasted image.png", "image/png", bytes.Length);
        return [new(file, _ => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false)))];
    }
}
