using Gaia.Sdk.Code;
using GaiaCode.Services;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GaiaCode.Controls;

public sealed partial class DebuggerView
{
    private string? capture;
    private bool previewVisible;

    internal void SetPreviewVisible(bool visible)
    {
        if (visible == previewVisible) return;
        previewVisible = visible;
        RenderScreenshot(visible ? Model.Snapshot?.Screenshot : null);
    }

    private void RenderScreenshot(string? jpeg)
    {
        PreviewHint.Visibility = Show(!string.IsNullOrEmpty(jpeg));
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

        async Task LoadPreviewAsync()
        {
            var image = await CaptureImage.DecodeAsync(jpeg);
            if (jpeg != capture)
                return;

            Preview.Source = image;
            PreviewHint.Text = BrowserHint();
        }

        _ = UiOperation.ObserveAsync(LoadPreviewAsync(), () =>
        {
            if (jpeg == capture)
                PreviewHint.Text = "Unable to open this capture. Request another frame.";
        });
    }

    private string BrowserHint() => Model.Running
        ? "Click the preview to interact with the isolated browser."
        : "Continue the program before clicking the preview.";

    private void PreviewTapped(object sender, TappedRoutedEventArgs args)
    {
        var point = args.GetPosition(Preview);
        if (PreviewClick(point.X, point.Y) is not { } request) return;

        args.Handled = true;
        Requested?.Invoke(request);
    }

    internal CodeDebugRequest? PreviewClick(double x, double y) =>
        Preview.Source is BitmapImage image && capture == Model.Snapshot?.Screenshot
            ? Model.PreviewClick(x, y, Preview.ActualWidth, Preview.ActualHeight, image.PixelWidth, image.PixelHeight)
            : null;
}
