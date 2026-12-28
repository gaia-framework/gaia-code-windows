using Gaia.Sdk.Code;

namespace GaiaCode.Models;

public readonly record struct BrowserViewport(int Width, int Height)
{
    public static BrowserViewport Legacy => new(1280, 720);

    public static BrowserViewport From(CodeDebugSnapshot? frame) =>
        frame is { ViewportWidth: int width, ViewportHeight: int height } &&
        CodeDebugRequest.ValidViewport(width, height) ? new(width, height) : Legacy;

    public static BrowserViewport? Fit(double width, double height, double zoom)
    {
        if (width <= 0 || height <= 0 || zoom is < 0.5 or > 2 ||
            !double.IsFinite(width) || !double.IsFinite(height) || !double.IsFinite(zoom))
            return null;

        var x = width / zoom;
        var y = height / zoom;
        // Apply a common scale when the display exceeds the guest's rendering budget.
        var scale = Math.Min(1, Math.Min(4096 / Math.Max(x, y), Math.Sqrt(8_388_608 / (x * y))));
        return new(Math.Clamp((int)(x * scale), 160, 4096), Math.Clamp((int)(y * scale), 160, 4096));
    }
}
