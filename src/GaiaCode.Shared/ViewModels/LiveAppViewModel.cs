using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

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

public sealed class LiveAppViewModel(CodeShell? shell)
{
    private readonly CodeDebugAdapter? adapter = shell?.AvailableAdapters.FirstOrDefault(candidate =>
        candidate.Id == "browser" && candidate.Offers("browser") && candidate.Modes.Contains("run"));

    public bool Available => adapter != null;

    public bool Active => shell?.Debug?.Active == true;

    public bool Open => Active && shell?.Debug?.Runtime == "browser";

    public bool Running => Open && shell?.Debug?.State == "running";

    public bool Input => Running && shell?.Debug?.BrowserInput != false && adapter?.Offers("browserInput") == true;

    public bool SupportsViewport => adapter?.Offers("browserViewport") == true;

    public bool Responsive => Input && SupportsViewport &&
        CodeDebugRequest.ValidViewport(shell?.Debug?.ViewportWidth, shell?.Debug?.ViewportHeight);

    public BrowserViewport Viewport => BrowserViewport.From(shell?.Debug);

    public static bool IsHtml(string? path) =>
        path?.EndsWith(".html", StringComparison.Ordinal) == true && CodeDebugRequest.ValidPath(path);

    public static string[] Entries(IEnumerable<string> paths) => paths.Where(IsHtml)
        .Distinct(StringComparer.Ordinal)
        .OrderByDescending(path => Path.GetFileName(path) == "index.html")
        .ThenBy(path => path.Length)
        .ThenBy(path => path, StringComparer.Ordinal)
        .ToArray();

    public CodeDebugRequest? Start(string path, BrowserViewport? size = null)
    {
        if (Active || !IsHtml(path) || adapter?.Supports(path) != true)
            return null;

        var start = new CodeDebugRequest("start", "browser", path, []) { Mode = "run" };
        return SupportsViewport && size is { } viewport
            ? start with { Width = viewport.Width, Height = viewport.Height }
            : start;
    }

    public CodeDebugRequest? Resize(BrowserViewport? desired) =>
        Responsive && desired is { } size && size != Viewport
            ? new("browserInput") { Operation = "resize", Width = size.Width, Height = size.Height }
            : null;

    // Both preview surfaces use a uniformly scaled image of the browser viewport.
    public static CodeDebugRequest? Click(double x, double y, double width, double height,
        int pixelWidth, int pixelHeight, BrowserViewport? viewport = null)
    {
        if (width <= 0 || height <= 0 || pixelWidth <= 0 || pixelHeight <= 0)
            return null;

        var scale = Math.Min(width / pixelWidth, height / pixelHeight);
        var renderedWidth = scale * pixelWidth;
        var renderedHeight = scale * pixelHeight;
        var u = (x - (width - renderedWidth) / 2) / renderedWidth;
        var v = (y - (height - renderedHeight) / 2) / renderedHeight;
        var size = viewport ?? BrowserViewport.Legacy;
        return u is >= 0 and < 1 && v is >= 0 and < 1
            ? new("click") { X = (int)(u * size.Width), Y = (int)(v * size.Height) }
            : null;
    }

    public CodeDebugRequest? Scroll(CodeDebugRequest? point, int delta, bool horizontal)
    {
        if (!Input || point is not { Action: "click" } || delta == 0)
            return null;

        var pixels = Math.Clamp(delta, -1200, 1200);
        return new("browserInput")
        {
            Operation = "scroll",
            X = point.X,
            Y = point.Y,
            DeltaX = horizontal ? pixels : 0,
            DeltaY = horizontal ? 0 : -pixels
        };
    }
}
