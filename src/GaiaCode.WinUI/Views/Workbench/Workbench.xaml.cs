using GaiaCode.Models;
using GaiaCode.Services;
using System.Net;
using GaiaCode.ViewModels;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;

namespace GaiaCode.Views;

public sealed partial class Workbench : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ReviewWindow? offline;
    private WindowsDebugger? desktopDebugger;

    private void OpenDesktopDebugger(object sender, RoutedEventArgs args)
    {
        if (desktopDebugger == null)
        {
            desktopDebugger = new WindowsDebugger();
            desktopDebugger.Closed += (_, _) => desktopDebugger = null;
        }

        desktopDebugger.Activate();
    }

    private CodeConnection? connection;
    private CodeCapabilities? access;
    public WorkbenchViewModel ViewModel { get; } = new();
    private CodeSession[] sessions => ViewModel.Sessions;
    private CodeSession? detail => ViewModel.Current;
    private CodeFile? opened;
    private bool busy;
    private bool dirty;
    private bool rendering;
    private bool closed;
    private bool closing;
    private bool narrow;
    private bool polling;
    private bool initializedLayout;
    private CodeModelChoice modelChoice => ViewModel.ModelChoice;
    private bool requiresRefresh;
    private (TurnRequest Request, Guid Key)? lastTurn;

    public Workbench()
    {
        InitializeComponent();
        BranchFlyout.Opening += (_, _) => PrepareWorkspaceSettings();
        BranchFlyout.Opened += async (_, _) => await LoadStartingBranchesAsync();
        BranchFlyout.Closed += (_, _) => CloseBranchPicker();
        BranchChoices.Opening += (_, _) => PrepareBranchChoices();
        BranchChoices.Opened += (_, _) => FocusBranchChoices();
        SelectedMedia.RemoveRequested += RemoveAttachment;
        History.ItemsSource = turns.Rows;
        View.Changed += ChooseView;
        VisibilityChanged += (_, args) =>
        {
            if (!args.Visible) BrowserView.Disconnect();
            else DispatcherQueue.TryEnqueue(SyncBrowser);
        };
        AppWindow.Changed += PresenterChanged;
        BrowserView.ActivityChanged += RenderBrowserActivity;
        View.LastClosed += () => ClosePane(View, new RoutedEventArgs());
        TrackPairingActivity();
        Divider.Adjust += ResizeSplit;
        Divider.Reset += ResetSplit;
        App.ApplyWindowBrand(this);
        Bindings.Update();
        var sidebar = Workspace.RegisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, (_, _) => LayoutPanes());
        var filePane = FilePanel.RegisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, (_, _) => UpdateFileBrowser());
        var fileMode = FilePanel.RegisterPropertyChangedCallback(SplitView.DisplayModeProperty, (_, _) => UpdateFileBrowser());
        LineNumbers.Bind(Source);
        PreviewPage.OpenRequested += FollowDocumentLink;
        PreviewPage.ActualThemeChanged += PreviewThemeChanged;
        timer.Tick += Poll;
        shellTimer.Tick += PollConsole;
        DebugPanel.Requested += DebugRequested;
        InitializeAppKeys();
        Scope.ItemsSource = ReviewViewModel.Scopes;
        Scope.SelectedIndex = 0;
        Patch.StageRequested += StageRequested;
        Patch.FoldChanged += UpdateFold;
        Patch.CommentRequested += CommentOnFile;
        AppWindow.Closing += BeforeClose;
        Closed += (_, _) =>
        {
            closed = true;
            sidebarRead.Cancel();
            BrowserView.Close();
            uploading.Cancel();
            CancelPage();
            Activated -= OnWindowActivated;
            AppWindow.Changed -= PresenterChanged;
            RemoveTray();
            StopSpeech();
            discovery.Cancel();
            timer.Stop();
            shellTimer.Stop();
            timer.Tick -= Poll;
            shellTimer.Tick -= PollConsole;
            DisposeAppControls();
            listing.Cancel();
            savingDraft.Cancel();
            Workspace.UnregisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, sidebar);
            FilePanel.UnregisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, filePane);
            FilePanel.UnregisterPropertyChangedCallback(SplitView.DisplayModeProperty, fileMode);
            PreviewPage.OpenRequested -= FollowDocumentLink;
            PreviewPage.ActualThemeChanged -= PreviewThemeChanged;
            PreviewPage.Clear();
            LineNumbers.Unbind();
            DebugPanel.Requested -= DebugRequested;
            DebugPanel.SetPreviewVisible(false);
            Divider.Adjust -= ResizeSplit;
            Divider.Reset -= ResetSplit;
            Patch.StageRequested -= StageRequested;
            Patch.FoldChanged -= UpdateFold;
            Patch.CommentRequested -= CommentOnFile;
            AppWindow.Closing -= BeforeClose;
            connection?.Dispose();
        };
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var wasNarrow = narrow;
        narrow = args.NewSize.Width < 820;
        Workspace.DisplayMode = narrow ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        Workspace.OpenPaneLength = Math.Min(286, args.NewSize.Width);
        Project.MaxHeight = Math.Clamp(args.NewSize.Height - 575, 40, 190);
        bool shortWindow = args.NewSize.Height < 580;
        SidebarActions.Orientation = shortWindow ? Orientation.Horizontal : Orientation.Vertical;
        SidebarActions.HorizontalAlignment = shortWindow ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        LinkedLabel.Visibility = RoutinesLabel.Visibility = RepositoriesLabel.Visibility = Show(!shortWindow);
        if (!initializedLayout || wasNarrow != narrow) Workspace.IsPaneOpen = !narrow;
        initializedLayout = true;
        LayoutPanes();
    }

    private void ToggleSidebar(object sender, RoutedEventArgs args) => Workspace.IsPaneOpen = !Workspace.IsPaneOpen;

    private void FitLocalActions(object sender, SizeChangedEventArgs args)
    {
        bool stacked = args.NewSize.Width < 400;
        for (int i = 0; i < LocalActions.Children.Count; i++)
        {
            var button = (Button)LocalActions.Children[i];
            Grid.SetColumn(button, stacked ? 0 : i % 2);
            Grid.SetColumnSpan(button, stacked ? 2 : 1);
            Grid.SetRow(button, stacked ? i : i / 2);
            button.Margin = new Thickness(0, Grid.GetRow(button) == 0 ? 0 : 8, 0, 0);
        }
    }

    private void FitSidebar(object sender, SizeChangedEventArgs args)
    {
        // Keep the virtualized list bounded. On short windows the whole navigation area
        // can scroll while the app header and connection controls stay reachable.
        const double listHeight = 144;
        var rows = SidebarContent.RowDefinitions;
        var minimum = rows.Where(row => row.Height.IsAuto).Sum(row => row.ActualHeight)
            + SidebarContent.RowSpacing * (rows.Count - 1)
            + SidebarContent.Padding.Top + SidebarContent.Padding.Bottom + listHeight;
        var available = SidebarViewport.ActualHeight;
        SidebarContent.Height = Math.Max(minimum, available);
        SidebarViewport.VerticalScrollMode =
            available < minimum ? ScrollMode.Enabled : ScrollMode.Disabled;
    }

    private async void InspectTray(object sender, RoutedEventArgs args)
        => await GuardedAsync(async () =>
        {
            var pid = new TextBox { Header = "Tray process ID", MaxLength = 10 };
            if (!await ConfirmAsync("Local Agent",
                $"From the GAIA Local Agent Preview tray menu, allow status checks for process {Environment.ProcessId}. " +
                "Enter the tray’s process ID below. This only checks the connection.", "Check", pid)) return;

            var state = int.TryParse(pid.Text, out var id)
                ? await WindowsAgentStatus.ReadAsync(id) : WindowsAgentState.Unavailable;
            bool canCheck = state is not (WindowsAgentState.Denied or WindowsAgentState.Unavailable)
                && await WindowsAgentStatus.CanCheckUpdatesAsync(id);
            if (closed) return;
            var dialog = new ContentDialog
            {
                Title = "Local Agent",
                Content = $"Device status · {WindowsAgentStatus.Describe(state)}",
                XamlRoot = Frame.XamlRoot,
                PrimaryButtonText = canCheck ? "Check for updates" : "",
                DefaultButton = ContentDialogButton.Close,
                CloseButtonText = "Done"
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || !canCheck || closed) return;
            var result = await WindowsAgentStatus.RequestUpdateCheckAsync(id);
            if (!closed)
                await new ContentDialog
                {
                    Title = "Local Agent updates",
                    Content = WindowsAgentStatus.UpdateCheckResult(result),
                    XamlRoot = Frame.XamlRoot,
                    CloseButtonText = "Done"
                }.ShowAsync();
        });

    private void ShowOffline(object sender, RoutedEventArgs args)
    {
        if (offline == null)
        {
            offline = new ReviewWindow();
            offline.Closed += (_, _) => offline = null;
        }

        offline.Activate();
    }

    private async void BeforeClose(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (closing)
            return;

        if (ShouldHide(false))
        {
            args.Cancel = true;
            HideInTray();
            return;
        }

        if (connection == null && resume == null && !busy)
            return;

        args.Cancel = true;
        if (!busy)
            await FinishCloseAsync();
    }

    private Task FinishCloseAsync()
    {
        return GuardedAsync(async () =>
        {
            if (!await MayCloseWithDraftAsync())
                return;

            if (quitting && desktopDebugger != null && !await desktopDebugger.RequestCloseAsync())
            {
                Warn("Finish the current debugger action before quitting GAIA Code.");
                return;
            }

            if (!await RememberWorkspaceAsync()) return;
            resume = null;
            if (connection != null)
                await DisconnectAsync(preserveDrafts: true);

            closing = true;
            if (quitting)
                offline?.Close();

            Close();
        });
    }

    private void PairKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if (args.Key != Windows.System.VirtualKey.Enter || !ConnectButton.IsEnabled) return;
        args.Handled = true;
        if (ReferenceEquals(sender, Endpoint))
        {
            Ticket.Focus(FocusState.Keyboard);
            return;
        }

        Pair(sender, args);
    }

    private async void Pair(object sender, RoutedEventArgs args)
    {
        if (!Uri.TryCreate(Endpoint.Text.Trim(), UriKind.Absolute, out var api) ||
            (api.Scheme != Uri.UriSchemeHttps && !(api.Scheme == Uri.UriSchemeHttp && api.IsLoopback)) ||
            api.UserInfo.Length != 0 || api.Query.Length != 0 || api.Fragment.Length != 0 ||
            !api.AbsolutePath.TrimEnd('/').EndsWith("/api/v1", StringComparison.Ordinal))
        {
            Warn("Enter an HTTPS or loopback endpoint ending in /api/v1 without credentials, queries or fragments.");
            Endpoint.Focus(FocusState.Programmatic);
            return;
        }

        if (string.IsNullOrWhiteSpace(Ticket.Password))
        {
            Warn("Enter the one-time code from GAIA Assistant.");
            Ticket.Focus(FocusState.Programmatic);
            return;
        }

        var code = Ticket.Password;
        Ticket.Password = string.Empty;
        await GuardedAsync(() => ConnectAsync(api, code));
    }

    private async Task ConnectAsync(Uri endpoint, string code)
    {
        var candidate = await CodeConnection.PairAsync(endpoint, code);
        if (closed)
        {
            await RevokeAsync(candidate);
            return;
        }
        if (StaySignedIn.IsChecked.GetValueOrDefault() && await EnrollAsync(endpoint, candidate)) return;
        await EnterWorkspaceAsync(endpoint, candidate);
    }

    private async Task EnterWorkspaceAsync(Uri endpoint, CodeConnection candidate)
    {
        try
        {
            var capabilities = await candidate.Sessions.RefreshCapabilitiesAsync();
            if (capabilities?.CanReview is not true)
                throw new InvalidDataException("Code unavailable.");

            await MatchRegistrationAsync(endpoint, capabilities.DraftScope);
            var list = await candidate.Sessions.ListAsync();
            if (capabilities.Projects || capabilities.Archive)
                navigator.Load(await LoadOrganizationAsync(candidate));
            access = capabilities;
            ViewModel.ReplaceSessions(list);
            ScheduleSidebarRead(list.Length);
            connection = candidate;
        }
        catch
        {
            if (registration != null) candidate.Dispose();
            else await RevokeAsync(candidate);
            throw;
        }

        pairedEndpoint = endpoint.AbsoluteUri.TrimEnd('/');
        catalogLoad = DiscoverSpeechAsync(candidate);
        pairing.RecordInput(DateTimeOffset.UtcNow);
        pairing.Schedule(DateTimeOffset.UtcNow, candidate.ExpiresAt, candidate.Renewable);
        SetDisconnectLabel();
        ServerName.Text = endpoint.Authority;
        ToolTipService.SetToolTip(WorkspaceTools, $"Connected to {endpoint.Authority} · Workspace tools");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(WorkspaceTools, $"Connected to {endpoint.Authority}. Workspace tools");
        Entry.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
        Target.ItemsSource = access.Targets;
        Target.SelectedIndex = !access.RepositoryOptional && access.Targets?.Length > 0 ? 0 : -1;
        RefreshProjects();
        Render();
        timer.Start();
        await OpenInitialSessionAsync(access);
    }

    private async Task OpenInitialSessionAsync(CodeCapabilities capabilities)
    {
        var requested = pendingLink;
        pendingLink = null;
        if (resume is { } prior && pairedEndpoint == prior.Endpoint && prior.Scope == AccountScope &&
            (prior.Id == null && capabilities.CanCreate || sessions.Any(item => item.Id == prior.Id && item.TargetId == prior.Target)))
        {
            await ResumeAsync(prior);
            resume = null;
            if (requested != null) await OpenListedSessionAsync(requested, sessions);
            return;
        }
        resume = null;
        if (requested != null)
        {
            await OpenListedSessionAsync(requested, sessions);
            return;
        }
        if (await RestoreBookmarkAsync()) return;
        if (Sessions.Items.OfType<SessionRow>().FirstOrDefault() is { } first)
            await OpenAsync(first.Session.Id);
    }

    private async void SignOut(object sender, RoutedEventArgs args)
        => await GuardedAsync(async () =>
        {
            if (registration != null && !await ConfirmAsync("Sign out and forget this device?",
                "This removes this PC’s key and saved drafts. Running tasks continue. Other devices stay signed in.", "Sign out")) return;
            if (registration == null && (group?.HasLocalChanges is true || windowGroups.Count > 0 || await HasInactiveDraftsAsync()) &&
                !await ConfirmAsync("Disconnect and remove saved drafts?",
                "Disconnecting removes drafts on this PC for every task under this account and server. Save any edits you want to keep first.",
                "Disconnect")) return;
            if (!await MayLeaveAsync()) return;
            await DisconnectAsync(preserveDrafts: false, signOut: true);
            resume = null;
        });

    private Task DisconnectAsync() => DisconnectAsync(preserveDrafts: registration != null);

    private async Task DisconnectAsync(bool preserveDrafts, bool signOut = false)
    {
        await EndSpeechAsync();
        await EndDraftAccessAsync(preserveDrafts);
        await ReleaseShellAsync();
        var previous = connection;
        timer.Stop();
        sidebarRead.Reset();
        nextSidebarRead = 0;
        connection = null;
        Renewal.IsOpen = false;
        PairHeader.Text = "Connect a workspace";
        Forget.Visibility = Visibility.Collapsed;
        access = null;
        ViewModel.Disconnect();
        ReadyOnly.IsChecked = ActiveOnly.IsChecked = AttentionOnly.IsChecked = Archived.IsChecked = false;
        SessionFilter.ItemsSource = null;
        Project.ItemsSource = null;
        ProjectList.Visibility = Visibility.Visible;
        Generation.Clear();
        lastTurn = null;
        lastRoutine = null;
        Target.ItemsSource = Sessions.ItemsSource = null;
        visibleRows = [];
        ToolTipService.SetToolTip(WorkspaceTools, null);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(WorkspaceTools, "Connection and workspace tools");
        Search.Text = ServerName.Text = Ticket.Password = "";
        Workspace.Visibility = Visibility.Collapsed;
        Entry.Visibility = Visibility.Visible;
        ResetWorkspace();
        Render();
        if (registration != null)
        {
            previous?.Dispose();
            if (signOut) await ForgetRegistrationAsync();
            else if (!closing) ShowRegistration();
        }
        else if (previous != null && !await RevokeAsync(previous))
            Warn("Disconnected on this device. Server revocation could not be confirmed.");
    }

    private static async Task<bool> RevokeAsync(CodeConnection client)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await client.LogoutAsync(timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or GaiaApiException)
        {
            return false;
        }
    }

    private async Task GuardedAsync(Func<Task> operation, bool submitting = false)
    {
        if (busy || closed) return;
        Feedback.IsOpen = false;
        SetBusy(true);
        try
        {
            if (submitting && connection is { } peer && !await ReadyToSubmitAsync(peer)) return;
            await operation();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException
            or GaiaApiException or InvalidDataException or ArgumentException)
        {
            await HandleOperationFailureAsync(error, submitting);
        }
        finally
        {
            if (!closed) SetBusy(false);
        }
    }

    private async Task<bool> ReadyToSubmitAsync(CodeConnection peer)
    {
        pairing.RecordInput(DateTimeOffset.UtcNow);
        await RenewIfDueAsync(peer, true);
        if (closed || connection != peer) return false;
        if (peer.ExpiresAt > DateTimeOffset.UtcNow) return true;
        await ExpireAsync();
        return false;
    }

    private async Task HandleOperationFailureAsync(Exception error, bool submitting)
    {
        if (ExplainVerification(error)) return;
        if (connection != null && error is (GaiaApiException { StatusCode: HttpStatusCode.Unauthorized }
            or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }))
        {
            await ExpireAsync();
        }
        else if (connection != null && error is (GaiaApiException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.NotFound }
            or HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.NotFound }))
        {
            resume = null;
            await DisconnectAsync();
            Warn(registration != null ? "Workspace access changed. Reconnect to see your available tasks." :
                "Access is unavailable. Check your endpoint and pair with a fresh code.");
        }
        else if (connection == null)
            Warn("Couldn’t connect. Check the HTTPS or loopback API endpoint and enter a fresh pairing code.");
        else if (AttachmentRejected(error, submitting))
        {
            Warn("The server could not accept these attachments. Check the model, file sizes and formats. Your draft is still here.");
        }
        else if (resume != null)
        {
            await ExpireAsync();
            Warn("Restoring your workspace was interrupted. Pair again to retry with your saved drafts.");
        }
        else
        {
            requiresRefresh = true;
            Warn(UnconfirmedOperationMessage(error));
        }
    }

    private bool AttachmentRejected(Exception error, bool submitting) =>
        submitting && ViewModel.Attachments.HasItems && error is GaiaApiException
        {
            StatusCode: HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType or
                HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity
        };

    private string UnconfirmedOperationMessage(Exception error) => error switch
    {
        GaiaApiException { StatusCode: HttpStatusCode.Conflict } =>
            "This workspace changed. Copy any unsaved edits and refresh before continuing.",
        GaiaApiException { StatusCode: HttpStatusCode.ServiceUnavailable }
            when HasLocalWorktree || detail == null && Target.SelectedItem is CodeTarget { Local: true } =>
            "The local workspace is unavailable. Check the paired agent and its grant, then refresh before trying again.",
        _ => "The result could not be confirmed. Refresh before taking another action."
    };

    private void Observe(Task operation, string failure)
    {
        var peer = connection;
        var session = detail;
        _ = UiOperation.ObserveAsync(operation, () =>
        {
            if (!closed && connection == peer && ReferenceEquals(detail, session))
                Warn(failure);
        });
    }

    private void Warn(string message)
    {
        Feedback.Message = message;
        Feedback.IsOpen = true;
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Endpoint.IsEnabled = !value && resume == null;
        ReturnButton.IsEnabled = TemporaryButton.IsEnabled = ForgetDevice.IsEnabled = StaySignedIn.IsEnabled = !value;
        Renew.IsEnabled = Forget.IsEnabled = Ticket.IsEnabled = ConnectButton.IsEnabled = Refresh.IsEnabled = Disconnect.IsEnabled =
            Sessions.IsEnabled = Create.IsEnabled = !value;
        AddProject.IsEnabled = ManageProject.IsEnabled = QuickPinProject.IsEnabled = !value;
        ReadyOnly.IsEnabled = ClearAttention.IsEnabled = ActiveOnly.IsEnabled =
            AttentionOnly.IsEnabled = Archived.IsEnabled = SessionFilter.IsEnabled = Project.IsEnabled =
            Pin.IsEnabled = Move.IsEnabled = Scope.IsEnabled = Patch.IsEnabled =
            SidePane.IsHitTestVisible = !value;
        UpdateControls();
    }

    private void UpdateControls()
    {
        bool available = !busy && !requiresRefresh && pendingStop == null;
        SessionActions.IsEnabled = available;
        UpdateAnswerControls();
        RoutinesButton.IsEnabled = available;
        HostedChecks.IsEnabled = !busy;
        bool discoverable = available && !dirty;
        UpdateApprovalControls();
        UpdateReviewChecks();
        RangeFrom.IsEnabled = RangeTo.IsEnabled = discoverable;
        CompareRange.IsEnabled = discoverable && RangeFrom.SelectedItem is SavedRevision start &&
            RangeTo.SelectedItem is SavedRevision end && start.Value != end.Value;
        Merge.Visibility = Show(access?.MergePreview is true && CanUseTerminal && opened != null && detail?.Review != null);
        Merge.IsEnabled = discoverable && !stale;
        LinkedButton.IsEnabled = RelatedRows.IsEnabled = RepositoryListButton.IsEnabled = discoverable;
        bool interactive = Interactive;
        Stop.IsEnabled = discoverable && detail?.CanStop is true;
        ImportGitHub.IsEnabled = UseRepository.IsEnabled = Permissions.IsEnabled = Rerun.IsEnabled = Target.IsEnabled = BranchOptions.IsEnabled = TaskBranch.IsEnabled =
            Generation.IsEnabled = ToggleComment.IsEnabled = Comment.IsEnabled =
            Commit.IsEnabled = Push.IsEnabled = ShowReview.IsEnabled = discoverable;
        Prompt.IsEnabled = discoverable && !awaitingSteerReceipt;
        RefreshFollowUpActions();
        Recover.IsEnabled = InspectRetained.IsEnabled = Archive.IsEnabled = Worktree.IsEnabled = CheckWorkspace.IsEnabled = discoverable;
        Commit.IsEnabled = Push.IsEnabled = discoverable && !stale;
        UpdateRecoveryControls(discoverable);
        UpdateSubmitButtons();
        View.IsEnabled = !busy && !dirty;
        UpdateFileControls(interactive && available && CanSwitchFile);
        UpdateDocumentControls(interactive && available);
        Execute.IsEnabled = Command.IsEnabled = CanUseTerminal && discoverable;
        UpdateEditorControls(interactive, available);
        UpdateTerminal();
    }

    private void UpdateEditorControls(bool interactive, bool available)
    {
        Source.IsReadOnly = stale || !interactive || opened == null || !available;
        UpdateFileBrowser();
        Discard.Visibility = Save.Visibility = Show(opened != null);
        Save.IsEnabled = !stale && available && interactive && dirty && (mergeDraft == null ||
            access?.MergePreview is true && CanUseTerminal && !MergeResolution.HasMarkers(Source.Text));
        Save.Content = mergeDraft == null ? "Save" : "Save merge";
        Discard.IsEnabled = (dirty || mergeDraft != null) && !busy;
    }

    private void DraftChanged(object sender, TextChangedEventArgs args) => UpdateSubmitButtons();

    private void DraftShortcut(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        static bool Down(Windows.System.VirtualKey key) =>
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (args.KeyStatus.WasKeyDown || !Down(Windows.System.VirtualKey.Control) ||
            Down(Windows.System.VirtualKey.Menu)) return;

        if (ReferenceEquals(sender, Prompt) && args.Key == Windows.System.VirtualKey.V &&
            !Down(Windows.System.VirtualKey.Shift) && TryPasteMedia())
        {
            args.Handled = true;
            return;
        }

        if (Down(Windows.System.VirtualKey.Shift))
        {
            if (ReferenceEquals(sender, Prompt) && args.Key == Windows.System.VirtualKey.Enter &&
                Steer.IsEnabled && Steer.Visibility == Visibility.Visible)
            {
                args.Handled = true;
                SubmitSteer(Steer, new RoutedEventArgs());
            }
            return;
        }

        if (ReferenceEquals(sender, Source) && args.Key == Windows.System.VirtualKey.S && Save.IsEnabled)
        {
            args.Handled = true;
            SaveFile(Save, new RoutedEventArgs());
        }
        else if (args.Key == Windows.System.VirtualKey.Enter)
        {
            SubmitShortcut(sender, args);
        }
    }

    private void SubmitShortcut(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if (ReferenceEquals(sender, Prompt) && Send.IsEnabled && Send.Visibility == Visibility.Visible)
        {
            args.Handled = true;
            Submit(Send, new RoutedEventArgs());
        }
        else if (ReferenceEquals(sender, AgentAnswer) && group != null && QuestionCard.Visibility == Visibility.Visible)
        {
            args.Handled = true;
            if (group.CanSubmit && ReviewAnswers.IsEnabled)
                ReviewGroup(ReviewAnswers, new RoutedEventArgs());
            else if (NextPending.IsEnabled)
                NavigateQuestion(NextPending, new RoutedEventArgs());
        }
        else if (ReferenceEquals(sender, AgentAnswer) && SendAnswer.IsEnabled && QuestionCard.Visibility == Visibility.Visible)
        {
            args.Handled = true;
            RespondToQuestion(SendAnswer, new RoutedEventArgs());
        }
        else if (ReferenceEquals(sender, Comment) && SendComment.IsEnabled && CommentForm.Visibility == Visibility.Visible)
        {
            args.Handled = true;
            AddComment(SendComment, new RoutedEventArgs());
        }
    }

    private void UpdateSubmitButtons()
    {
        if (Send == null || SendComment == null || Prompt == null || Comment == null) return;
        var enabled = !busy && !requiresRefresh && !dirty && pendingStop == null;
        var hasPrompt = enabled && !awaitingSteerReceipt && !string.IsNullOrWhiteSpace(Prompt.Text);
        var canAttach = UpdateAttachments();
        Steer.IsEnabled = hasPrompt && CanSteer && !ViewModel.Attachments.HasItems;
        if (detail?.CanQueue is true)
            Send.Visibility = Show(!string.IsNullOrWhiteSpace(Prompt.Text));
        Send.IsEnabled = hasPrompt && canAttach &&
            CanSendToSelection;
        SendComment.IsEnabled = enabled && !string.IsNullOrWhiteSpace(Comment.Text);
    }

    private async void Reload(object sender, RoutedEventArgs args) => await GuardedAsync(RefreshWorkspaceAsync);

    private async Task RefreshWorkspaceAsync()
    {
        if (connection == null) return;
        if (dirty && !await ConfirmAsync("Reload the file?", "This discards unsaved file edits. Message drafts are kept.", "Reload")) return;
        if (dirty && !await RemoveDraftAsync()) return;

        sidebarRead.Reset();
        var next = await connection.Sessions.RefreshCapabilitiesAsync();
        if (next?.DraftScope != access?.DraftScope)
        {
            await DisconnectAsync();
            Warn("Workspace identity changed. Pair again to continue.");
            return;
        }
        if (next?.CanReview is not true)
        {
            await DisconnectAsync();
            Warn("Code is unavailable for this account.");
            return;
        }

        var list = await connection.Sessions.ListAsync();
        navigator.Load(next.Projects || next.Archive ? await connection.ProjectsAsync() : null);
        var selected = list.FirstOrDefault(item => item.Id == detail?.Id);
        access = next;
        ViewModel.ReplaceSessions(list);
        ScheduleSidebarRead(list.Length);
        RefreshProjects();
        RefreshTargets(next);
        if (selected != null)
        {
            await RefreshSelectedSessionAsync(connection, selected, next);
        }
        else if (detail != null)
        {
            await ReleaseShellAsync();
            ResetWorkspace();
            Warn("That session is no longer available.");
        }
        requiresRefresh = awaitingSteerReceipt = false;
        FilterSessions();
        Render();
    }

    private void RefreshTargets(CodeCapabilities next)
    {
        var selectedTarget = (Target.SelectedItem as CodeTarget)?.Id;
        if (next.Targets is not { Length: > 0 }) useRepository = false;
        Target.ItemsSource = next.Targets;
        var previous = next.Targets?.FirstOrDefault(item => item.Id == selectedTarget);
        if (previous == null && selectedTarget != null && ChoosingRepository && (!string.IsNullOrWhiteSpace(Prompt.Text) ||
            !string.IsNullOrWhiteSpace(TaskBranch.Text) || ViewModel.Attachments.HasItems))
        {
            Target.SelectedItem = null;
            Warn("The selected repository is no longer available. Choose a repository for your draft.");
        }
        else Target.SelectedItem = previous ?? (next.RepositoryOptional ? null : next.Targets?.FirstOrDefault());
    }

    private async Task RefreshSelectedSessionAsync(CodeConnection peer, CodeSession selected, CodeCapabilities capabilities)
    {
        var nextDetail = await peer.Sessions.GetAsync(selected.Id);
        if (closed || peer != connection || detail?.Id != selected.Id) return;
        var changed = nextDetail.Version != detail.Version;
        var previousScope = review.Scope;
        var path = opened?.Path;
        if (dirty || changed) ResetFiles();
        Accept(nextDetail);
        if (HasLocalWorktree && capabilities.WorktreeStatus) await VerifyLocalAsync();
        if (previousScope is not ("branch" or "range") && review.Scope != previousScope && Scope.Visibility == Visibility.Visible)
        {
            Scope.SelectedItem = ReviewViewModel.Scopes.First(item => item.Key == previousScope);
            await ReadScopeAsync(previousScope);
        }
        if (Interactive && View.SelectedItem == FilesTab && opened == null)
        {
            await LoadFilesAsync();
            if (path != null) await RestoreFileAsync(path);
        }
    }

    private async void StartNew(object sender, RoutedEventArgs args)
        => await GuardedAsync(async () =>
        {
            if (!await MayLeaveAsync()) return;
            await ReleaseShellAsync();
            ResetWorkspace();
            Render();
            if (narrow) Workspace.IsPaneOpen = false;
        });

    private void TargetChanged(object sender, SelectionChangedEventArgs args)
    {
        if (BranchFlyout is { IsOpen: true }) BranchFlyout.Hide();
        RefreshBranchOptions();
        UpdateSubmitButtons();
        if (AgentDebug != null && ChoosingRepository) UpdatePermissions();

        if (TargetDescription != null)
            TargetDescription.Text = Target.SelectedItem switch
            {
                CodeTarget { Local: true } => "Review the base commit before starting. Uncommitted changes stay in the original checkout.",
                CodeTarget => "GAIA runs this task on the selected server in a separate checkout. The base branch stays unchanged until you merge.",
                _ => ""
            };
    }

    private async void OpenSession(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is not SessionRow selected) return;
        await GuardedAsync(async () =>
        {
            if (selected.Session.Id == detail?.Id)
            {
                if (narrow) Workspace.IsPaneOpen = false;
                return;
            }
            if (await MayLeaveAsync()) await OpenAsync(selected.Session.Id);
        });

        // A click can select the row before its read fails or a discard is declined.
        if (!closed && connection != null && detail?.Id != selected.Session.Id)
            FilterSessions();
    }

    private async Task OpenAsync(string id)
    {
        if (connection is not { } peer) return;
        var next = await peer.Sessions.GetAsync(id);
        if (closed || peer != connection) return;
        ViewModel.ValidateSelection(next);
        if (shellSession != id) await ReleaseShellAsync();
        ResetWorkspace();
        Accept(next);
        await RestoreQuestionGroupAsync(next);
        await VerifyLocalAsync();
        if (narrow) Workspace.IsPaneOpen = false;
    }


    private void ResetWorkspace()
    {
        branchRequest.Reset();
        useRepository = false;
        if (access is { RepositoryOptional: true }) Target.SelectedItem = null;
        BranchFlyout.Hide();
        BrowserView.Disconnect();
        applyNewTaskDefault = true;
        StopSpeech();
        ClearDocuments();
        permissionOwner = null;
        if (DelegationPicker.Items.Count > 0) DelegationPicker.SelectedIndex = 0;
        PermissionFlyout.Hide();
        mergeDraft = null;
        opened = null;
        CancelPage();
        turns.Clear();
        ViewModel.ClearSelection();
        pendingSteer = null;
        awaitingSteerReceipt = false;
        ClearStop();
        ResetLocalStatus();
        Sessions.SelectedItem = null;
        dirty = false;
        requiresRefresh = false;
        Output.Text = Command.Text = Prompt.Text = Comment.Text = Source.Text = FileStatus.Text = ShellState.Text = "";
        TaskBranch.Text = "";
        ClearListing();
        sideRequest++;
        sidePending = false;
        Question.IsEnabled = true;
        SideTranscript.Text = Question.Text = "";
        expanded = false;
        paneOpen = true;
        requestedPane = false;
        View.Reset();
        Scope.SelectedIndex = 0;
    }

    private void Accept(CodeSession snapshot)
    {
        if (snapshot.Id != detail?.Id && snapshot.Id != callPanel?.SessionId)
            StopSpeech();
        bool switched = detail?.Id != snapshot.Id;
        var followLatest = switched || FollowingConversation;
        if (switched)
        {
            ToggleComment.IsChecked = false;
            RelatedGroup.IsExpanded = false;
            CancelPage();
        }
        var previousTurns = turns.Total;
        var changed = detail == null || snapshot.Id != detail.Id || detail.Version != snapshot.Version;
        var keepThread = !switched && detail?.InProgress is true && !snapshot.InProgress &&
            Body.Visibility == Visibility.Collapsed && CanvasGrid.ActualWidth is > 0 and < 950;
        var priorSessions = sessions;
        ViewModel.Accept(snapshot);
        ReconcileSteer(snapshot);
        ReconcileStop(snapshot);
        if (keepThread)
        {
            paneOpen = false;
            requestedPane = false;
        }
        turns.Accept(snapshot.Id, ViewModel.Conversation, followLatest);
        // A status update must not pull the user out of the archive they are browsing.
        if (switched && Archived.IsChecked.GetValueOrDefault() && !navigator.IsArchived(snapshot))
            Archived.IsChecked = false;
        if (changed)
        {
            ResetLocalStatus();
        }

        if (switched || priorSessions != sessions)
            FilterSessions(revealSelection: switched);
        Render();
        if (followLatest && !turns.HasLater) FollowConversation(snapshot.Id, previousTurns, switched);
    }

    // During a call the live transcript is the conversation’s tail.
    private bool FollowingConversation => !turns.HasLater && (callPanel?.Active is true && !readingEarlierCall ||
        Conversation.ScrollableHeight - Conversation.VerticalOffset <= 12);

    private void FollowConversation(string session, int previousTurns, bool switched)
    {
        if (callPanel?.Active is true)
            DispatcherQueue.TryEnqueue(ScrollToVoice);
        else if ((turns.Total > previousTurns || switched) && turns.Total > 1)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (detail?.Id == session) ScrollToLatest();
            });
        }
    }

    private string? ActiveModel => Generation.Active;

    private void FitOptions(object sender, SizeChangedEventArgs args)
        => FitComposerActions(args.NewSize.Width);

    private void FitComposerActions(double width)
    {
        var queue = detail?.CanQueue is true;
        var showIcons = width >= 440 || !CanSteer;
        PermissionText.Visibility = Show(width >= (CanSteer ? 630 : 510));
        SteerIcon.Visibility = Show(showIcons);
        QueueIcon.Visibility = Show(queue && showIcons);
        QueueLabel.Visibility = Show(queue);
    }

    private (string, long)? priorReview;

    private void Render()
    {
        rendering = true;
        var live = detail;
        bool create = access is { CanStartSession: true };
        bool interactive = Interactive;
        ThreadTitle.Text = live?.Title ?? (create ? "New session" : "Choose a session");
        var conversation = ViewModel.Conversation;
        DisplayContext(conversation.Run?.Context);
        CompactionStatus.Visibility = Show(conversation.Compaction.Length > 0);
        RenderAgentQuestion();
        RenderApproval();
        ToolTipService.SetToolTip(SessionActions, live == null ? ThreadTitle.Text : $"{live.Title}\n{conversation.Context}");
        UpdateHistory();
        CurrentReplies.Visibility = Show(conversation.Clarifications.Length > 0);
        CurrentSteering.Visibility = Show(conversation.Steering.Length > 0);
        TurnSummary.Visibility = Show(conversation.TurnSummary.Length > 0);
        Summary.Visibility = Show(!string.IsNullOrWhiteSpace(conversation.Summary));
        SyncSpeech();
        var queued = live is { QueuedPrompt: not null, InProgress: true } ? live : null;
        ConfigureGeneration(live, queued != null);
        CheckWorkspace.Visibility = Show(CanVerifyWorktree);
        Queued.Visibility = Show(queued != null);
        QueuedAttachments.Connect(connection, live?.Id, queued?.QueuedAttachments);
        LatestAttachments.Connect(connection, live?.Id, conversation.Attachments);
        ShowReview.Visibility = Show(WorkspaceAvailable && !ViewModel.Related.Visible);
        var scope = ViewModel.Related.Visible ? $"Workspace actions for {live?.Repository}" : "Workspace actions";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(RepositoryMenu, scope);
        ToolTipService.SetToolTip(RepositoryMenu, scope);
        BackToConversation.Visibility = Show(VisibleParent() != null);
        WorktreeActions.Visibility = Worktree.Visibility = Show(HasLocalWorktree);
        UpdatePermissions();
        Observe(RenderEvidenceAsync(live), "Couldn’t display the browser captures.");
        ConversationBody.Visibility = Show(live != null);
        Conversation.Visibility = Show(live != null || callPanel != null);
        SideTab.Visibility = Show(live != null && access?.SideChat is true);
        RefreshPinButtons();
        RenderSessionActions(live, create);
        RenderWorkspaceTabs(live, interactive);
        Discussion.Visibility = Show(conversation.Discussion.Length > 0);
        InspectRetained.Visibility = Show(access?.Allows(live, "snapshot") is true);
        Recover.Visibility = Show(access?.Allows(live, "recover") ?? false);
        UpdateRevisionActions(live);
        UpdateReviewChecks();
        RenderComposer(live, create);
        rendering = false;
        UpdateSubmitButtons();
        DisplayPanel();
    }

    private void ConfigureGeneration(CodeSession? live, bool queued)
    {
        var chosen = modelChoice.Resolve(access, live, Generation.Model);
        var choices = access?.GetModelChoices() ?? [];
        if (live == null && applyNewTaskDefault && access?.CanChooseModel(null) is true)
        {
            chosen = access.SelectModel(speech.CodingModel);
            applyNewTaskDefault = false;
        }
        Generation.Visibility = Show(!queued);
        Generation.Configure(choices, chosen, live?.Model ?? access?.Model ?? (choices is [var only] ? only : null),
            !queued && access?.CanChooseModel(live) is true, ViewModel.Reasoning,
            selected =>
            {
                ViewModel.Reasoning.Refresh(access, live, selected);
                if (!rendering) UpdateSubmitButtons();
            }, access);
    }

    private void RenderSessionActions(CodeSession? live, bool create)
    {
        Create.Visibility = Show(create);
        SessionsTitle.Visibility = Show(!create);
        RoutinesButton.Visibility = Show(access?.CanRunRoutines is true);
        LinkedButton.Visibility = Show(access is { Available: true, Projects: true, CanReview: true });
        HostedChecks.Visibility = Show(access?.CanInspectCi(live) ?? false);
        RebaseBranch.Visibility = Show(access?.CanRebase(live) is true);
        RenderRepositoryPicker(create, live);
        Grid.SetRow(ComposerViewport, live == null ? 1 : 2);
        Grid.SetRowSpan(ComposerViewport, live == null ? 2 : 1);
        ChooseSessionHint.Visibility = Show(!create && live == null);
        ChooseSessionHint.Text = sessions.Length == 0
            ? "No sessions are available for this connection."
            : "Choose a session from the sidebar to review it here.";
    }

    private void RenderWorkspaceTabs(CodeSession? live, bool interactive)
    {
        FilesTab.Visibility = Show(interactive);
        var showTerminal = CanUseTerminal || SupportsShell;
        TerminalTab.Visibility = Show(showTerminal);
        AppTab.Visibility = Show(SupportsShell);
        BrowserTab.Visibility = Show(BrowserAvailable);
        RenderBrowserActivity(BrowserSnapshot());
        TerminalTab.Header = LocalDebugger ? "Debugger" : "Terminal";
        View.RefreshTools();
        if (live == null || live.Review == null || priorReview != (live.Id, live.Version) ||
            rangeOffered != OffersRange)
        {
            ResetReview(live);
            priorReview = live == null ? null : (live.Id, live.Version);
        }
        LayoutPanes();
    }

    private void RenderComposer(CodeSession? live, bool create)
    {
        Send.Visibility = Show(live == null ? create : live.CanContinue || live.CanQueue);
        Steer.Visibility = Show(CanSteer);
        FitComposerActions(ComposerFields.ActualWidth);
        var sendAction = live switch
        {
            null when ChatWithoutRepository => "Start chat",
            null => "Start task",
            { ChatOnly: true } when ChoosingRepository => "Attach and send",
            { CanQueue: true } => "Queue follow-up",
            _ => "Send follow-up"
        };
        SendArrow.Visibility = Show(live?.CanQueue is not true);
        Send.Style = (Style)Application.Current.Resources[live?.CanQueue is true ? "QueueAction" : "SendAction"];
        AutomationProperties.SetName(Send, sendAction);
        ToolTipService.SetToolTip(Send, live?.CanQueue is true
            ? "Run a separate follow-up after this task (Ctrl+Enter)"
            : $"{sendAction} (Ctrl+Enter)");
        UpdateStopNotice();
        Stop.Visibility = Show(access?.CanCreate is true && live?.CanStop is true);
        Prompt.Visibility = CanSteer ? Visibility.Visible : Send.Visibility;
        RefreshFollowUpActions();
    }

    private void DisplayPanel()
    {
        Review.Visibility = Show(View.SelectedItem == View.Items[0]);
        Checks.Visibility = Show(View.SelectedItem == ChecksTab);
        Editor.Visibility = Show(View.SelectedItem == FilesTab);
        Terminal.Visibility = Show(View.SelectedItem == TerminalTab);
        LiveApp.Visibility = Show(View.SelectedItem == AppTab);
        SyncBrowser();
        SidePane.Visibility = Show(View.SelectedItem == SideTab);
        UpdateTerminal();
        Composer.Visibility = Show(Queued.Visibility == Visibility.Visible || HasSavedPermissions || access?.CanCreate is true &&
            (detail == null ? access.CanStartSession : detail.CanContinue || detail.CanQueue || detail.CanStop));
        ComposerViewport.Visibility = Show((detail != null || callPanel == null) &&
            (Composer.Visibility == Visibility.Visible || QuestionCard.Visibility == Visibility.Visible ||
             ApprovalCard.Visibility == Visibility.Visible || StopNotice.Visibility == Visibility.Visible));
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
