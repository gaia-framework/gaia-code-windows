using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GaiaCode.Controls;

public sealed partial class DebuggerView
{
    private string? capture;

    private async void RenderScreenshot(string? jpeg)
    {
        if (capture == jpeg)
        {
            if (Preview.Source != null)
                PreviewHint.Text = BrowserHint();

            return;
        }

        capture = jpeg;
        Preview.Source = null;
        PreviewHint.Text = "Capture a fresh frame before interacting with the browser.";
        if (string.IsNullOrEmpty(jpeg))
            return;

        try
        {
            var image = await CaptureImage.DecodeAsync(jpeg);
            if (jpeg != capture)
                return;

            Preview.Source = image;
            PreviewHint.Text = BrowserHint();
        }
        catch (Exception error) when (CaptureImage.IsInvalid(error))
        {
            if (jpeg == capture)
                PreviewHint.Text = "Unable to open this capture. Request another frame.";
        }
    }

    private string BrowserHint() => Model.Running
        ? "Click the preview to interact with the isolated browser."
        : "Continue the program before clicking the preview.";

    private void PreviewTapped(object sender, TappedRoutedEventArgs args)
    {
        if (Preview.Source is not BitmapImage image || !Model.Offers("browser") || !Model.Running)
            return;

        var point = args.GetPosition(Preview);
        var scale = Math.Min(Preview.ActualWidth / image.PixelWidth, Preview.ActualHeight / image.PixelHeight);
        var width = scale * image.PixelWidth;
        var height = scale * image.PixelHeight;
        var x = (point.X - (Preview.ActualWidth - width) / 2) / width;
        var y = (point.Y - (Preview.ActualHeight - height) / 2) / height;
        if (x is >= 0 and < 1 && y is >= 0 and < 1)
            Requested?.Invoke(new("click") { X = (int)(x * 1280), Y = (int)(y * 720) });
    }
}
