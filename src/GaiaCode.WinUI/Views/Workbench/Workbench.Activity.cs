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
    private ContextUsage? displayedContext;

    private void DisplayContext(ContextUsage? context)
    {
        if (displayedContext == context)
            return;

        displayedContext = context;
        ContextMeter.Visibility = Show(context != null);
        if (context == null)
        {
            ContextFlyout.Hide();
            ContextRing.Value = 0;
            ContextPercent.Text = InputBudget.Text = OutputReserve.Text = ContextMeasured.Text = "";
            AutomationProperties.SetName(ContextMeter, "");
            return;
        }

        // Keep the trigger compact while preserving the exact count for screen readers.
        var snapshot = context.Snapshot;
        ContextRing.Value = (double)context.Percent;
        AutomationProperties.SetName(ContextMeter, $"Context window · {context.Description}");
        ContextPercent.Text = context.Label;
        InputMeter.Maximum = snapshot.UsableTokens;
        InputMeter.Value = snapshot.InputTokens;
        InputBudget.Text = $"{snapshot.InputTokens:N0} of {snapshot.UsableTokens:N0} input tokens used";
        OutputReserve.Text = $"{snapshot.WindowTokens:N0} total · {snapshot.ReservedOutputTokens:N0} reserved for output";
        var source = snapshot.Accuracy == "estimated" ? "Estimated" : "Measured";
        ContextMeasured.Text = $"{source} for the last request at {snapshot.At.ToLocalTime():g}. " +
            "Includes instructions and tools." +
            (snapshot.Accuracy == "estimated" ? " The provider’s count may differ." : "");
    }

    private void FitContext(object sender, object args)
    {
        ContextSheet.Width = Math.Clamp(Frame.ActualWidth - 48, 180, 320);
        ContextViewport.MaxHeight = Math.Clamp(Frame.ActualHeight - 90, 120, 360);
    }

    private void ConnectRun(object sender, RoutedEventArgs args)
    {
        var view = (RunActivityView)sender;
        view.Fetch = ReadCaptureAsync;
        view.FetchAgent = ReadAgentAsync;
        view.BindFile = button => button.SetBinding(UIElement.VisibilityProperty, new Microsoft.UI.Xaml.Data.Binding
        {
            Source = FilesTab,
            Path = new PropertyPath(nameof(FilesTab.Visibility))
        });
        view.Copy = (data, options) => copyPage(data, options);
        view.Open = OpenActivityFile;
    }

    private async Task<CodeAgentPage> ReadAgentAsync(string activityId, string agentId, string? before,
        CancellationToken token)
    {
        bool Includes(CodeTurn? turn) => turn?.Activity is { } activity && activity.Id == activityId &&
            activity.Agents?.Any(agent => agent?.Id == agentId) == true;

        bool Visible() => Includes(detail?.History?.LastOrDefault()) || turns.Rows.Any(turn => Includes(turn.Turn));

        if (closed || connection is not { } peer || detail is not { } task || !Visible())
            throw new OperationCanceledException();

        try
        {
            var result = await peer.Sessions.GetAgentMessagesAsync(task.Id, activityId, agentId, before, token);
            if (closed || peer != connection || task.Id != detail?.Id || !Visible() ||
                peer.ExpiresAt <= DateTimeOffset.UtcNow)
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

    private bool ContainsTool(CodeRunEntry entry) =>
        detail?.History?.LastOrDefault()?.Activity?.Entries?.Contains(entry) == true ||
        turns.Rows.Any(turn => turn.Turn.Activity?.Entries?.Contains(entry) == true);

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
