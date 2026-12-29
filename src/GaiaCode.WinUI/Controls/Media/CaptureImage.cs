using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace GaiaCode.Controls;

internal static class CaptureImage
{
    public static Task<BitmapImage> DecodeAsync(string jpeg, int maxWidth = 1280, int maxEncodedLength = 4_000_000)
    {
        if (string.IsNullOrEmpty(jpeg) || jpeg.Length > maxEncodedLength)
            throw new InvalidDataException();

        return DecodeAsync(Convert.FromBase64String(jpeg), maxWidth);
    }

    public static async Task<BitmapImage> DecodeAsync(byte[] bytes, int maxWidth = 1280)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
        }

        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.JpegDecoderId, stream);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > 16_777_216)
            throw new InvalidDataException();

        var image = new BitmapImage { DecodePixelWidth = (int)Math.Min(maxWidth, decoder.PixelWidth) };
        stream.Seek(0);
        await image.SetSourceAsync(stream);
        return image;
    }

    public static bool IsInvalid(Exception error) => error is InvalidDataException or FormatException or ArgumentException or
        System.Runtime.InteropServices.COMException or IOException or InvalidOperationException;
}
