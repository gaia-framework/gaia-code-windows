using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace GaiaCode.Controls;

/// <summary>Displays a static repository document. Only validated workspace links may leave the viewer.</summary>
public sealed class DocumentViewer : Grid
{
    private const string Origin = "https://gaia-document.invalid/";
    private const string Headers = "Content-Type: text/html; charset=utf-8\r\n" +
        "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n" +
        "Content-Security-Policy: sandbox; " + DocumentPreview.Policy;

    private sealed record Page(string Url, InMemoryRandomAccessStream Stream,
        IReadOnlyDictionary<string, DocumentLink> Links);

    private readonly TextBlock message = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(16),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private CancellationTokenSource? current;
    private WebView2? browser;
    private Action? detachBrowser;
    private Task<WebView2>? initializing;
    private Page? page;
    private ulong? wrapperId;
    private ulong? frameId;
    internal event Action<DocumentLink>? OpenRequested;

    public DocumentViewer()
    {
        Children.Add(message);
        Unloaded += (_, _) => Clear();
    }

    // Keep one private renderer warm while switching tabs within an authorized workspace.
    // Invalidate the content and link map immediately, even when a pending load completes late.
    internal void Reset()
    {
        current?.Cancel();
        current = null;
        wrapperId = null;
        frameId = null;
        if (page == null) return;
        page.Stream.Dispose();
        page = null;
        if (browser == null) return;
        browser.Visibility = Visibility.Collapsed;
        if (initializing?.IsCompletedSuccessfully == true)
        {
            try
            {
                browser.CoreWebView2.Stop();
                browser.CoreWebView2.Navigate("about:blank");
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Recreate the private view on the next request if its process exited.
                Clear();
            }
        }
    }

    internal void Clear()
    {
        current?.Cancel();
        current = null;
        wrapperId = null;
        frameId = null;
        page?.Stream.Dispose();
        page = null;
        initializing = null;
        if (browser == null) return;
        var last = browser;
        browser = null;
        var detach = detachBrowser;
        detachBrowser = null;
        try
        {
            detach?.Invoke();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // An exited WebView process has already discarded its event registrations.
        }
        Children.Remove(last);
        last.Close();
    }

    internal async Task ShowAsync(string path, string source, Func<string, CancellationToken, Task<string?>> readStyle,
        string? fragment = null)
    {
        Reset();
        using var pending = new CancellationTokenSource();
        current = pending;
        message.Text = "Preparing preview…";
        try
        {
            var document = await DocumentPreview.RenderAsync(path, source, ActualTheme == ElementTheme.Dark,
                sheet => readStyle(sheet, pending.Token), pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            var view = await (initializing ??= CreateBrowserAsync());
            if (view != browser || pending.IsCancellationRequested) return;
            var url = Origin + Guid.NewGuid().ToString("N");
            var buffer = new InMemoryRandomAccessStream();
            try
            {
                using var writer = new DataWriter(buffer);
                writer.WriteString(document.Html);
                await writer.StoreAsync();
                writer.DetachStream();
                pending.Token.ThrowIfCancellationRequested();
                buffer.Seek(0);
                page = new Page(url, buffer, document.Links);
            }
            catch
            {
                buffer.Dispose();
                throw;
            }
            var suffix = string.IsNullOrEmpty(fragment) ? "" : "#" + Uri.EscapeDataString(fragment);
            // Only this small, trusted wrapper goes through NavigateToString. Large documents
            // are served to the sandbox from memory, without an HTTP server or a file URL.
            var envelope = "<!doctype html><meta http-equiv=\"Content-Security-Policy\" " +
                $"content=\"default-src 'none'; style-src 'unsafe-inline'; frame-src {Origin}\">" +
                "<style>html,body,iframe{width:100%;height:100%;border:0;margin:0;display:block}</style>" +
                $"<iframe sandbox=\"\" title=\"File preview\" referrerpolicy=\"no-referrer\" src=\"{url}{suffix}\"></iframe>";
            view.Visibility = Visibility.Visible;
#if GAIA_SMOKE
            frameReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
#endif
            view.CoreWebView2.NavigateToString(envelope);
            message.Text = "";
        }
        catch (Exception) when (pending.IsCancellationRequested)
        {
            // The replacement document owns the preview and its status.
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Unavailable();
        }
        finally
        {
            if (current == pending) current = null;
        }
    }

    private void Unavailable()
    {
        Clear();
        message.Text = "Preview unavailable. Choose View source to read or edit this file.";
    }

    private async Task<WebView2> CreateBrowserAsync()
    {
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GAIA Code", "OfflinePreview");
        var view = new WebView2 { AllowDrop = false };
        browser = view;
        Children.Add(view);
        var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, profile, null);
        if (browser != view) throw new OperationCanceledException();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await view.EnsureCoreWebView2Async(environment, options);
        if (browser != view) throw new OperationCanceledException();
        var core = view.CoreWebView2;
        var settings = core.Settings;
        settings.IsScriptEnabled = false;
        settings.IsWebMessageEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.BasicAuthenticationRequested += (_, e) => e.Cancel = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += Requested;
        core.NavigationStarting += Starting;
        core.NavigationCompleted += Completed;
        core.FrameNavigationStarting += FrameStarting;
        core.FrameNavigationCompleted += FrameCompleted;
        core.ProcessFailed += Failed;
        detachBrowser = () =>
        {
            core.WebResourceRequested -= Requested;
            core.NavigationStarting -= Starting;
            core.NavigationCompleted -= Completed;
            core.FrameNavigationStarting -= FrameStarting;
            core.FrameNavigationCompleted -= FrameCompleted;
            core.ProcessFailed -= Failed;
        };
        return view;

        void Requested(object? sender, CoreWebView2WebResourceRequestedEventArgs e) =>
            ServeDocument(view, environment, e);

        void Starting(object? sender, CoreWebView2NavigationStartingEventArgs e) =>
            StartWrapper(view, e);

        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            // A failed navigation from the preceding tab can arrive after the next tab has opened.
            if (e.NavigationId == wrapperId) CheckNavigation(view, e);
        }

        void FrameStarting(object? sender, CoreWebView2NavigationStartingEventArgs e) =>
            StartFrame(view, e);

        void FrameCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (view != browser || e.NavigationId != frameId) return;
            CheckNavigation(view, e);
#if GAIA_SMOKE
            if (e.IsSuccess) frameReady?.TrySetResult();
#endif
        }

        void Failed(object? sender, CoreWebView2ProcessFailedEventArgs e) =>
            HandleProcessFailure(view, e.ProcessFailedKind);
    }

    private void ServeDocument(WebView2 view, CoreWebView2Environment environment,
        CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (view == browser && page is { } active &&
            e.ResourceContext == CoreWebView2WebResourceContext.Document &&
            e.Request.Method == "GET" && Matches(e.Request.Uri, active))
        {
            var content = active.Stream.CloneStream();
            e.Response = environment.CreateWebResourceResponse(content, 200, "OK", Headers);
        }
        else e.Response = environment.CreateWebResourceResponse(null, 403, "Offline preview", "");
    }

    private void StartWrapper(WebView2 view, CoreWebView2NavigationStartingEventArgs e)
    {
        if (e.Uri == "about:blank") return;
        e.Cancel = view != browser || page == null || e.IsUserInitiated ||
            !e.Uri.StartsWith("data:text/html;", StringComparison.OrdinalIgnoreCase);
        if (!e.Cancel) wrapperId = e.NavigationId;
    }

    private void StartFrame(WebView2 view, CoreWebView2NavigationStartingEventArgs e)
    {
        if (e.Uri == "about:blank") return;
        var active = page;
        if (view == browser && active != null && Matches(e.Uri, active))
        {
            frameId = e.NavigationId;
            return;
        }
        e.Cancel = true;
        if (view == browser && active != null && e.IsUserInitiated && active.Links.TryGetValue(e.Uri, out var link))
            DispatcherQueue.TryEnqueue(() =>
            {
                if (view == browser && ReferenceEquals(page, active)) OpenRequested?.Invoke(link);
            });
    }

    private void HandleProcessFailure(WebView2 view, CoreWebView2ProcessFailedKind kind)
    {
        if (kind is CoreWebView2ProcessFailedKind.BrowserProcessExited or
            CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (browser == view) Unavailable();
            });
    }

    private void CheckNavigation(WebView2 view, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (view != browser || page == null || e.IsSuccess ||
            e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
        var failed = page;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (browser == view && ReferenceEquals(page, failed)) Unavailable();
        });
    }

    private static bool Matches(string uri, Page document) =>
        uri == document.Url || uri.StartsWith(document.Url + "#", StringComparison.Ordinal);

#if GAIA_SMOKE
    private TaskCompletionSource? frameReady;

    internal WebView2? RendererForTest => browser;

    internal async Task ClickGuideLinkAsync(int x = 102, int y = 72)
    {
        // A pointer event addressed to the private smoke WebView only. No desktop input or page script.
        var core = browser!.CoreWebView2;
        foreach (var type in new[] { "mousePressed", "mouseReleased" })
        {
            var input = new { type, x, y, button = "left", clickCount = 1 };
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                System.Text.Json.JsonSerializer.Serialize(input));
        }
    }

    internal async Task CaptureAsync(string name)
    {
        if (browser == null) throw new InvalidOperationException("Document preview did not initialize.");
        using var capture = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        if (frameReady != null) await frameReady.Task.WaitAsync(capture.Token);
        await Task.Delay(500, capture.Token);
        using var output = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
        output.Seek(0);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(output);
        var pixels = (await decoder.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            Windows.Graphics.Imaging.BitmapAlphaMode.Straight, new Windows.Graphics.Imaging.BitmapTransform(),
            Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation,
            Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage)).DetachPixelData();
        output.Seek(0);
        await using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        await output.AsStreamForRead().CopyToAsync(file, capture.Token);
        // Black text may differ from a transparent background only in alpha.
        if (!pixels.Where((value, i) => Math.Abs(value - pixels[i % 4]) > 35).Any())
            throw new InvalidOperationException("Document rendering produced an empty surface.");
    }
#endif
}
