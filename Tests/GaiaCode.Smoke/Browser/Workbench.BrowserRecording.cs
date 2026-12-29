#if GAIA_SMOKE
using Microsoft.UI.Xaml.Media.Imaging;
using System.Diagnostics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    // Opt-in isolated proof. Only this QA workbench's visual tree, never the user's desktop.
    private async Task RecordBrowserAsync(CancellationToken stop)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_BROWSER_RECORD") != "1") return;

        var elapsed = Stopwatch.StartNew();
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "browser-recording"));
        var manifest = Path.Combine(folder.FullName, "frames.txt");
        await using var index = File.CreateText(manifest);
        for (var i = 0; i < 600 && !stop.IsCancellationRequested; i++)
        {
            var frame = new RenderTargetBitmap();
            var time = elapsed.ElapsedMilliseconds;
            await frame.RenderAsync(Frame);
            using var stream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            var pixels = await frame.GetPixelsAsync();
            using var reader = DataReader.FromBuffer(pixels);
            var bytes = new byte[pixels.Length];
            reader.ReadBytes(bytes);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                (uint)frame.PixelWidth, (uint)frame.PixelHeight, 96, 96, bytes);
            await encoder.FlushAsync();
            stream.Seek(0);
            var name = $"frame-{i:D4}.png";
            await using var file = File.Create(Path.Combine(folder.FullName, name));
            // Finish the frame before publishing it in the manifest, even if stop was requested.
            await stream.AsStreamForRead().CopyToAsync(file, CancellationToken.None);
            await index.WriteLineAsync($"{time} {name}");
            try
            {
                var remaining = Math.Max(1, 150 - (elapsed.ElapsedMilliseconds - time));
                await Task.Delay(TimeSpan.FromMilliseconds(remaining), stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
#endif
