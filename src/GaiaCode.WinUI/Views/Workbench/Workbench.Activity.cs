using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private void DisplayContext(ContextUsage? context)
    {
        ContextMeter.Visibility = Show(context != null);
        ContextPercent.Text = context?.Label ?? "";
        ContextRing.Value = context == null ? 0 : (double)Math.Min(100m, context.Percent);
        AutomationProperties.SetName(ContextMeter, context == null ? "" : $"Context window · {context.Description}");
        ToolTipService.SetToolTip(ContextMeter, context == null ? null : $"Context · {context.Description}");
    }

    private async void InspectContext(object sender, RoutedEventArgs args)
    {
        if (ViewModel.Conversation.Run?.Context is not { } context || !ContextMeter.IsEnabled) return;
        var snapshot = context.Snapshot;
        var label = snapshot.Accuracy == "estimated" ? "Estimated" : "Measured";
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = $"{label} input · Last request at {snapshot.At.ToLocalTime():g}",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(new TextBlock
        {
            Text = $"{context.Label} used · {snapshot.InputTokens:N0} of {snapshot.UsableTokens:N0} input tokens",
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(new ProgressBar
        {
            Minimum = 0,
            Maximum = snapshot.UsableTokens,
            Value = snapshot.InputTokens
        });
        content.Children.Add(new TextBlock
        {
            Text = $"{snapshot.WindowTokens:N0} total · {snapshot.ReservedOutputTokens:N0} reserved for output",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(new TextBlock
        {
            Text = "Includes instructions, tools and context from this request. " +
                "The percentage uses the input budget after reserving output." +
                (snapshot.Accuracy == "estimated" ? " The provider’s count may differ." : ""),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap
        });
        var dialog = new ContentDialog
        {
            XamlRoot = Frame.XamlRoot,
            Title = "Context window",
            Content = new ScrollViewer { Content = content, MaxHeight = 360 },
            CloseButtonText = "Close"
        };
        ContextMeter.IsEnabled = false;
        try { await dialog.ShowAsync(); }
        finally { ContextMeter.IsEnabled = true; }
    }

    private void ConnectRun(object sender, RoutedEventArgs args)
    {
        var view = (RunActivityView)sender;
        view.Fetch = ReadCaptureAsync;
        view.BindFile = button => button.SetBinding(UIElement.VisibilityProperty, new Microsoft.UI.Xaml.Data.Binding
        {
            Source = FilesTab,
            Path = new PropertyPath(nameof(FilesTab.Visibility))
        });
        view.Copy = (data, options) => copyPage(data, options);
        view.Open = OpenActivityFile;
    }

    private bool ContainsTool(CodeRunEntry entry) => detail?.History?.Any(turn =>
        turn?.Activity?.Entries?.Contains(entry) == true) == true;

    private async Task<CodeRunDetail> ReadCaptureAsync(CodeRunEntry entry, CancellationToken token)
    {
        if (closed || connection is not { } peer || detail is not { } task || !ContainsTool(entry))
            throw new OperationCanceledException();

        try
        {
            var result = await peer.Sessions.GetActivityDetailAsync(task.Id, entry, token);
            if (closed || peer != connection || task.Id != detail?.Id || !ContainsTool(entry)
                || peer.ExpiresAt <= DateTimeOffset.UtcNow)
                throw new OperationCanceledException();

            return result;
        }
        catch (Exception error) when (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
            or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
        {
            if (!closed && connection == peer && !busy) await GuardedAsync(() => Task.FromException(error));
            throw;
        }
    }

    private async void OpenActivityFile(CodeRunEntry entry)
    {
        if (closed || busy || !Interactive || stale || requiresRefresh || !CanSwitchFile || !ContainsTool(entry)
            || entry.Path is not { } path) return;

        paneOpen = true;
        View.SelectedItem = FilesTab;
        LayoutPanes();
        await SwitchDocumentAsync(path);
    }
}
