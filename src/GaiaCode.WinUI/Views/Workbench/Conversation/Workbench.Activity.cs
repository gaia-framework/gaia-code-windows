using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private void DisplayContext(ContextUsage? context) => ContextMeter.Display(context);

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

    private void OpenActivityFile(CodeRunEntry entry)
    {
        if (closed || busy || !Interactive || stale || requiresRefresh || !CanSwitchFile || !ContainsTool(entry)
            || entry.Path is not { } path) return;

        paneOpen = true;
        View.SelectedItem = FilesTab;
        LayoutPanes();
        Observe(SwitchDocumentAsync(path), "Couldn’t open the activity file.");
    }
}
