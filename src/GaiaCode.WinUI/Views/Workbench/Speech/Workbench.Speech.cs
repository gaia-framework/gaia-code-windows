using Gaia.Sdk.Code;
using GaiaCode.Audio;
using GaiaCode.Controls;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using System.Net;
using Gaia.Sdk.Core;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly ClipPlayback playback = new(WindowsVoiceAudio.PlayClipAsync);
    private Func<IVoiceAudio> voiceDevice = () => new WindowsVoiceAudio();
    private SpeechPreferenceStore preferences = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GAIA Code", "Preferences"));
    private CodeSpeechCatalog catalog = new([], []);
    private SpeechSettings speech = new(new([], []), new());
    private string? speechScope;
    private CancellationTokenSource? discovery;
    private Task? catalogLoad;
    private bool hasCatalog;
    private bool applyNewTaskDefault = true;
    private VoicePanel? callPanel;
    private (CodeConnection Peer, VoicePanel Panel, CodeVoiceTask? Task)? pendingVoiceRead;
    private bool readingEarlierCall;
    private bool voiceAnchorPending;
    private ContentDialog? settingsDialog;
    private readonly HashSet<ReplyActions> actionBars = [];

    private async Task DiscoverSpeechAsync(CodeConnection peer)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        discovery = timeout;
        CodeSpeechCatalog next = new([], []);
        bool available = false;
        try
        {
            next = await peer.Speech.GetCatalogAsync(timeout.Token);
            available = true;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or GaiaApiException
            or System.Text.Json.JsonException or InvalidOperationException)
        {
            // Speech is optional on older servers. Its availability must not block access to a task.
        }
        finally
        {
            if (discovery == timeout)
                discovery = null;
        }

        if (closed || peer != connection)
            return;

        hasCatalog = available;
        catalog = next;
        speechScope = access?.DraftScope ?? catalog.Account;
        speech = new(catalog, preferences.Load(pairedEndpoint, speechScope));
        Frame.RequestedTheme = (ElementTheme)speech.Theme;
        if (detail == null && ActiveModel == access?.Model && string.IsNullOrWhiteSpace(Prompt.Text) &&
            speech.CodingModel is { } model && access?.CanChooseModel(null) == true && access.ModelChoices.Contains(model))
            Generation.ModelList.SelectedItem = model;
        SyncSpeech();
    }

    private async void ShowSettings(object sender, RoutedEventArgs args)
    {
        if (busy || connection is not { } peer || settingsDialog != null || callPanel?.Active == true)
            return;

        SettingsButton.IsEnabled = false;
        try
        {
            if (catalogLoad is { IsCompleted: false })
                await catalogLoad;
            else if (!hasCatalog)
                await DiscoverSpeechAsync(peer);
            if (peer != connection || closed)
                return;

            var edit = new SpeechSettings(catalog, speech.Selected);
            var panel = new SpeechSettingsPanel(pairedEndpoint, catalog, edit, string.IsNullOrEmpty(speechScope)
                ? "The tray choice stays on this PC. Other settings last until you disconnect."
                : "The tray choice applies across GAIA accounts on this PC. Other settings are specific to this account.", access?.CanChooseModel(null) == true ? access.ModelChoices : []);
            panel.TrayBehavior = trayBehavior;
            settingsDialog = new ContentDialog
            {
                Title = "Settings",
                RequestedTheme = Frame.RequestedTheme,
                XamlRoot = Frame.XamlRoot,
                Content = panel,
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel"
            };
            if (await settingsDialog.ShowAsync() != ContentDialogResult.Primary || peer != connection || closed)
                return;

            playback.Stop();
            StopSpeech();
            if (detail == null && speech.CodingModel != edit.CodingModel)
                applyNewTaskDefault = true;
            var behavior = panel.TrayBehavior;
            if (trayBehavior != behavior)
            {
                ConfigureTray(behavior);
                if (!trayStore.Save(behavior))
                    Warn("The system tray preference applies until you restart GAIA Code.");
            }

            speech = edit;
            Frame.RequestedTheme = (ElementTheme)speech.Theme;
            if (!string.IsNullOrWhiteSpace(speechScope) && !preferences.Save(pairedEndpoint, speechScope, speech.Selected))
                Warn("Settings applied for this connection. Windows could not save them on this device.");
            Render();
        }
        finally
        {
            SettingsButton.IsEnabled = true;
            settingsDialog = null;
        }
    }

    private void RebindAnswer(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is ReplyActions bar && actionBars.Contains(bar))
            BindAnswer(bar);
    }

    private void ConnectAnswer(object sender, RoutedEventArgs args)
    {
        var bar = (ReplyActions)sender;
        if (actionBars.Add(bar))
            bar.Unloaded += ReleaseAnswer;

        BindAnswer(bar);
    }

    private void ReleaseAnswer(object sender, RoutedEventArgs args)
    {
        var bar = (ReplyActions)sender;
        bar.Unloaded -= ReleaseAnswer;
        actionBars.Remove(bar);
    }

    private void BindAnswer(ReplyActions bar)
    {
        var current = ViewModel.Conversation;
        if (bar == TurnActions || bar == SummaryActions)
        {
            string? answer = detail?.History?.LastOrDefault()?.Summary;
            var active = current.TurnSummary.Length > 0 ? TurnActions : SummaryActions;
            if (bar == active)
                bar.Attach(CurrentRun, turns.LatestIndex, answer ?? "", playback, speech.Read.Available && callPanel?.Active != true, SpeakAsync, CopyAnswer);
            else
            {
                if (ReferenceEquals(playback.Owner, bar))
                    playback.Stop();
                bar.Visibility = Visibility.Collapsed;
            }
        }
        else if (bar.DataContext is ConversationTurn turn && bar.Parent is FrameworkElement { Parent: StackPanel row } &&
            row.Children.OfType<RunActivityView>().FirstOrDefault() is { } activity)
            bar.Attach(activity, turn.Index, turn.Summary, playback, speech.Read.Available && callPanel?.Active != true, SpeakAsync, CopyAnswer);

        UpdateQuoteAction(bar);
    }

    private void SyncSpeech()
    {
        if (callPanel == null && hasCatalog && detail != null && connection is { } peer)
            MountVoice(peer, null, false);
        UpdateCallStrip();
        LatestAnswer.Visibility = TurnSummary.Visibility;
        LatestStatus.Visibility = Summary.Visibility;
        foreach (var bar in actionBars)
            BindAnswer(bar);
    }

    private bool CopyAnswer(string answer)
    {
        var data = new DataPackage();
        data.SetText(answer);
        try
        {
            return copyPage(data, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private async Task SpeakAsync(ReplyActions bar)
    {
        if (speech.Read.Choice == null)
        {
            Warn("Your saved read-aloud voice is unavailable. Choose a voice in Settings.");
            return;
        }

        if (callPanel?.Active == true || connection is not { } peer || detail is not { } session ||
            speech.Read.Choice is not { } choice || bar.Index < 0 ||
            !(bar.Index == turns.LatestIndex && session.History?.LastOrDefault()?.Summary == bar.Answer ||
              turns.HasAnswer(bar.Index, bar.Answer)))
            return;

        int index = bar.Index;
        try
        {
            await playback.ToggleAsync(bar, async (part, token) =>
            {
                await RenewIfDueAsync(peer, true);
                token.ThrowIfCancellationRequested();
                if (peer != connection || session.Id != detail?.Id)
                    throw new OperationCanceledException();

                return await peer.Speech.ReadAsync(session.Id, index, choice, part, token);
            });
        }
        catch (Exception error)
        {
            if (!closed && peer == connection && detail?.Id == session.Id)
                Warn(error is GaiaApiException { StatusCode: HttpStatusCode.NotFound }
                    ? "This response is no longer available for read aloud."
                    : "Couldn’t play the response. Check the selected voice in Settings and try again.");
        }
    }

    private async void OpenCall(object sender, RoutedEventArgs args)
    {
        if (settingsDialog != null || !hasCatalog || busy ||
            connection is not { } peer || access == null)
            return;

        if (callPanel?.Active == true || ReferenceEquals(sender, VoiceHistory) && callPanel != null)
        {
            ShowInlineVoice(sender, args);
            return;
        }
        if (speech.Call.Choice == null)
        {
            Warn("Your saved call voice is unavailable. Choose a voice in Settings.");
            return;
        }
        if (dirty || requiresRefresh)
        {
            Warn("Save your changes and refresh the task before starting a voice call.");
            return;
        }

        CodeVoiceTask? task = null;
        if (detail == null)
        {
            if (!access.CanCreate || Target.SelectedItem is not CodeTarget target ||
                (ActiveModel ?? access.Model) is not { Length: > 0 } model)
            {
                Warn("Select a repository and coding model before starting a voice task.");
                return;
            }

            string? expected = null;
            var workspace = RequestedAgentWorkspace;
            if (target.Local)
            {
                await GuardedAsync(async () =>
                {
                    var snapshot = await peer.RepositoryStatusAsync(target.Id);
                    var description = DescribeBranch(target, snapshot, model, workspace);
                    if (await ConfirmAsync("Use a new worktree for voice tasks?", description, "Continue"))
                        expected = snapshot.Base;
                }, submitting: true);
                if (expected == null || connection != peer || closed || detail != null || !ReferenceEquals(Target.SelectedItem, target))
                    return;
            }

            task = new(target.Id, model, ViewModel.Reasoning.ForRequest(access, model), RequestedPermissions(),
                CurrentProject?.Id, expected) { Delegation = RequestedDelegation, AgentWorkspace = workspace };
        }

        StopSpeech();
        MountVoice(peer, task, true);
        if (detail == null)
        {
            Conversation.Visibility = Visibility.Visible;
            ComposerViewport.Visibility = Visibility.Collapsed;
        }
        FocusVoice();
    }

    private void MountVoice(CodeConnection peer, CodeVoiceTask? task, bool setup)
    {
        var session = detail;
        var grants = session?.Permissions ?? task?.Permissions;
        string policy = grants?.AutoApprove == true ? "Auto for eligible tools" : "Ask when required";
        string debugging = grants?.Debug == true ? "Debugging on" : "Debugging off";
        string repository = session?.Repository ?? (Target.SelectedItem as CodeTarget)?.Name ?? "New session";
        string description = $"{repository} · {task?.Model ?? session?.Model}\n{policy} · {debugging}";
        if (DelegationMode.For(task?.Delegation ?? session?.Delegation) is { } delegation)
        {
            var workspace = session == null ? AgentWorkspaceChoice.From(task?.AgentWorkspace)
                : AgentWorkspaceChoice.Saved(session);
            description += $" · {delegation.Name} · {workspace.Name}";
        }
        if (session != null)
            description += " · Saved session permissions";

        void AddTranscript(string text)
        {
            if (closed || peer != connection || callPanel?.SessionId != detail?.Id || Prompt.Visibility != Visibility.Visible)
                return;

            Prompt.Text = string.IsNullOrWhiteSpace(Prompt.Text) ? text : $"{Prompt.Text.TrimEnd()}\n\n{text}";
            Prompt.SelectionStart = Prompt.Text.Length;
            Prompt.Focus(FocusState.Programmatic);
        }

        async Task<CodeSpeechAudio> ReadClipAsync(string sessionId, string clipId, CancellationToken token)
        {
            await RenewIfDueAsync(peer, true);
            token.ThrowIfCancellationRequested();
            if (closed || peer != connection || sessionId != detail?.Id || callPanel?.SessionId != sessionId)
                throw new OperationCanceledException();

            return await peer.Speech.ReplayAsync(sessionId, clipId, token);
        }

        var panel = new VoicePanel(peer.Speech, session?.Id, task, description, speech.Call, playback, voiceDevice,
            AddTranscript, CopyAnswer, ReadClipAsync);
        callPanel = panel;
        VoiceHost.Content = panel;
        panel.StateChanged += UpdateCallStrip;
        panel.ScrollRequested += ScrollToVoice;
        panel.SessionChanged += async () =>
        {
            if (closed || peer != connection || callPanel != panel || panel.SessionId == null) return;
            pendingVoiceRead = (peer, panel, task);
            await RefreshVoiceSessionAsync();
        };
        panel.Dismissed += () =>
        {
            if (detail != null || callPanel != panel) return;
            StopSpeech();
            Render();
            Prompt.Focus(FocusState.Programmatic);
        };
        Observe(panel.InitializeAsync(setup), "Couldn’t load saved calls.");
    }

    private void UpdateCallStrip()
    {
        bool active = callPanel?.Active == true;
        bool changed = active != (CallStrip.Visibility == Visibility.Visible);
        CallStrip.Visibility = Show(active);
        VoiceHistory.Visibility = Show(!active && hasCatalog && detail != null && callPanel?.HistoryUnavailable != true);
        VoiceButton.Visibility = Show(!active && hasCatalog && speech.Call.Available &&
            (detail != null || access?.CanCreate == true));
        SettingsButton.IsEnabled = !active;
        if (changed)
            foreach (var bar in actionBars)
                BindAnswer(bar);
        if (callPanel is not { Active: true } panel)
        {
            if (changed) VoiceCommandsFlyout.Hide();
            if (CallQuestionBar.Visibility == Visibility.Visible)
            {
                SetQuestionFolded(false);
                UpdateAnswerControls();
                LayoutPanes();
                ScrollToQuestion();
            }

            return;
        }

        VoiceGroupHelp.Visibility = Show(access?.GroupedQuestions == true);
        if (CallLabel.Text != panel.Label)
            CallLabel.Text = panel.Label;
        TypeInCall.Visibility = Show(panel.CanType);
        MuteCall.IsEnabled = panel.Ready;
        ResumeAudioLabel.Visibility = Show(panel.AudioPaused);
        MuteGlyph.Glyph = panel.AudioPaused ? "\uE768" : panel.Muted ? "\uE74F" : "\uE720";
        string action = panel.AudioPaused ? "Resume audio with microphone off" : panel.Muted ? "Unmute" : "Mute";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(MuteCall, action);
        ToolTipService.SetToolTip(MuteCall, action);
    }

    private void FocusVoice(bool type = false)
    {
        if (turns.HasLater)
            ReturnToLatest();
        if (CanvasGrid.ActualWidth < 950)
        {
            paneOpen = false;
            Workspace.IsPaneOpen = false;
        }
        expanded = false;
        LayoutPanes();
        // On short windows the review can fill the thread. Give the transcript
        // room only when requested. The question and tool decision stay reachable.
        if (callPanel?.Active == true && QuestionCard.Visibility == Visibility.Visible &&
            Conversation.ViewportHeight < (type ? 260 : 180))
        {
            SetQuestionFolded(true);
            UpdateAnswerControls();
            ComposerViewport.ChangeView(null, 0, null, true);
        }

        if (callPanel != null)
            Observe(callPanel.RevealAsync(type), "Couldn’t open the call transcript.");
    }

    private void ScrollToVoice()
    {
        if (closed || callPanel == null || turns.HasLater)
            return;

        readingEarlierCall = false;
        Conversation.UpdateLayout();
        var bottom = VoiceHost.TransformToVisual(Conversation).TransformPoint(default).Y + VoiceHost.ActualHeight;
        var offset = Conversation.VerticalOffset + bottom - Conversation.ViewportHeight;
        Conversation.ChangeView(null, Math.Clamp(offset, 0, Conversation.ScrollableHeight), null, true);
    }

    private void PreserveVisibleCall(object sender, SizeChangedEventArgs args)
    {
        // The code task can add messages above a full transcript. Its own size
        // does not change, but the last spoken reply moves below the viewport.
        if (args.NewSize.Height != args.PreviousSize.Height && args.NewSize.Height > 0)
            QueueVoiceAnchor();
    }

    private void QueueVoiceAnchor()
    {
        if (voiceAnchorPending || closed || readingEarlierCall || turns.HasLater ||
            callPanel is not { Active: true } panel || Thread.Visibility != Visibility.Visible)
            return;

        voiceAnchorPending = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            voiceAnchorPending = false;
            if (callPanel == panel && panel.Active && !readingEarlierCall) ScrollToVoice();
        });
    }

    private void FollowVoice(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Height <= args.PreviousSize.Height)
            return;

        if (callPanel?.Active != true)
        {
            // A saved transcript can arrive just after the first scroll to the latest turn.
            // Only follow the new disclosure if the reader was already at the end.
            if (args.PreviousSize.Height == 0 && !turns.HasLater && turns.Total > 1)
            {
                var panel = callPanel;
                var addedHeight = args.NewSize.Height;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!closed && callPanel == panel && panel?.Active == false &&
                        Conversation.ScrollableHeight - Conversation.VerticalOffset <= addedHeight + 12)
                        ScrollToLatest();
                });
            }

            return;
        }

        QueueVoiceAnchor();
    }

    private void ShowInlineVoice(object sender, RoutedEventArgs args) => FocusVoice();

    private void TypeVoiceMessage(object sender, RoutedEventArgs args) => FocusVoice(true);

    private void MuteVoice(object sender, RoutedEventArgs args) => callPanel?.ToggleMute();

    private void EndVoice(object sender, RoutedEventArgs args) => callPanel?.End();

    private async Task RefreshVoiceSessionAsync()
    {
        if (closed || busy || dirty || pendingVoiceRead is not { } pending)
            return;

        pendingVoiceRead = null;
        var (peer, panel, task) = pending;
        if (peer != connection || panel != callPanel || panel.SessionId is not { } id)
            return;

        bool created = task != null && detail == null;
        await GuardedAsync(async () =>
        {
            CodeSession next;
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                next = await peer.Sessions.GetAsync(id, limit.Token);
            }
            catch (Exception error) when (ReadRetry.TemporaryFailure(error))
            {
                // The command already has a task ID. Retry only its read on the
                // regular poll, including when there is no selected task yet.
                if (!closed && peer == connection && panel == callPanel)
                {
                    pendingVoiceRead ??= pending;
                    retryRead.Fail(Environment.TickCount64);
                    Warn(Offline);
                }

                return;
            }

            if (closed || peer != connection || callPanel != panel || dirty)
                return;

            Recovered();
            if (created)
            {
                Search.Text = "";
                SelectAllSessions();
                if (CanvasGrid.ActualWidth < 950)
                {
                    Workspace.IsPaneOpen = false;
                    paneOpen = false;
                }
                // Keep typed work as a follow-up draft. It was never part of the spoken request.
                lastTurn = null;
                permissionOwner = null;
            }

            if (next.Version >= (detail?.Version ?? 0))
            {
                if (next.Version != detail?.Version)
                    ResetFiles();
                Accept(next);
                if (created)
                    DispatcherQueue.TryEnqueue(ScrollToVoice);
                if (HasLocalWorktree && access?.WorktreeStatus == true)
                    await VerifyLocalAsync();
            }
            if (created && access?.Projects == true && !string.IsNullOrEmpty(task?.ProjectId))
            {
                navigator.Load(await peer.ProjectsAsync());
                RefreshProjects();
            }
        });
    }

    private void PauseSpeech()
    {
        playback.Stop();
        callPanel?.End();
    }

    private void StopSpeech()
    {
        playback.Stop();
        var panel = callPanel;
        if (panel == null)
            return;

        callPanel = null;
        pendingVoiceRead = null;
        panel.StateChanged -= UpdateCallStrip;
        panel.ScrollRequested -= ScrollToVoice;
        panel.Dispose();
        VoiceHost.Content = null;
        UpdateCallStrip();
    }

    private async Task EndSpeechAsync()
    {
        var panel = callPanel;
        StopSpeech();
        settingsDialog?.Hide();
        catalogLoad = null;
        await Task.WhenAll(discovery?.CancelAsync() ?? Task.CompletedTask, panel?.StopAsync() ?? Task.CompletedTask);
        catalog = new([], []);
        hasCatalog = false;
        speech = new(catalog, new());
        speechScope = null;
        Frame.RequestedTheme = ElementTheme.Default;
    }
}
