using System.Net;
using GaiaCode.ViewModels;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;

namespace GaiaCode;

public sealed partial class Workbench : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ReviewWindow? offline;
    private CodeConnection? connection;
    private CodeCapabilities? access;
    private CodeSession[] sessions = [];
    private CodeSession? detail;
    private CodeFile? opened;
    private bool busy;
    private bool dirty;
    private bool rendering;
    private bool closed;
    private bool closing;
    private bool narrow;
    private bool polling;
    private bool initializedLayout;
    private readonly CodeModelChoice modelChoice = new();
    private bool requiresRefresh;
    private (string? Id, long? Version, string? Target, string? Model, string? Base, string Text, Guid Key)? lastTurn;

    public Workbench()
    {
        InitializeComponent();
        LineNumbers.Bind(Source);
        timer.Tick += Poll;
        shellTimer.Tick += PollConsole;
        Scope.ItemsSource = ReviewModel.Scopes;
        Scope.SelectedIndex = 0;
        Patch.StageRequested += StageRequested;
        AppWindow.Closing += BeforeClose;
        Closed += (_, _) =>
        {
            closed = true;
            listing?.Cancel();
            timer.Stop();
            shellTimer.Stop();
            connection?.Dispose();
        };
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var wasNarrow = narrow;
        narrow = args.NewSize.Width < 820;
        Workspace.DisplayMode = narrow ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        Workspace.OpenPaneLength = Math.Min(275, args.NewSize.Width);
        if (!initializedLayout || wasNarrow != narrow) Workspace.IsPaneOpen = !narrow;
        initializedLayout = true;
        Rerun.Content = args.NewSize.Width < 600 ? "Rerun" : "Rerun checks";
        LayoutPanes();
    }

    private void ToggleSidebar(object sender, RoutedEventArgs args) => Workspace.IsPaneOpen = !Workspace.IsPaneOpen;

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
                    Title = "Local Agent updates", Content = WindowsAgentStatus.UpdateCheckResult(result),
                    XamlRoot = Frame.XamlRoot, CloseButtonText = "Done"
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
        if (closing || connection == null && resume == null && !busy) return;
        args.Cancel = true;
        if (busy) return;
        await GuardedAsync(async () =>
        {
            if (!await MayLeaveAsync()) return;

            resume = null;
            await DisconnectAsync();
            closing = true;
            Close();
        });
    }

    private async void Pair(object sender, RoutedEventArgs args)
    {
        if (!Uri.TryCreate(Endpoint.Text.Trim(), UriKind.Absolute, out var api) || string.IsNullOrWhiteSpace(Ticket.Password))
        {
            Warn("Enter your GAIA endpoint ending in /api/v1 and a one-time pairing code.");
            return;
        }

        var code = Ticket.Password;
        Ticket.Password = string.Empty;
        await GuardedAsync(() => ConnectAsync(api, code));
    }

    private async Task ConnectAsync(Uri endpoint, string code)
    {
        var candidate = await CodeConnection.PairAsync(endpoint, code);
        try
        {
            var capabilities = await candidate.Sessions.DiscoverAsync();
            if (capabilities?.CanReview != true)
                throw new InvalidDataException("Code unavailable.");

            var list = await candidate.Sessions.ListAsync();
            if (capabilities.Projects) navigator.Load(await candidate.ProjectsAsync());
            access = capabilities;
            sessions = list;
            connection = candidate;
        }
        catch
        {
            await RevokeAsync(candidate);
            throw;
        }

        pairedEndpoint = endpoint.AbsoluteUri.TrimEnd('/');
        ServerName.Text = endpoint.Authority;
        Entry.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Disconnect.Visibility = Menu.Visibility = Visibility.Visible;
        Target.ItemsSource = access.Targets;
        Target.SelectedIndex = access.Targets?.Length > 0 ? 0 : -1;
        RefreshProjects();
        Render();
        timer.Start();
        if (resume is { } prior && pairedEndpoint == prior.Endpoint &&
            sessions.Any(item => item.Id == prior.Id && item.TargetId == prior.Target))
        {
            await ResumeAsync(prior);
            resume = null;
            return;
        }
        resume = null;
        if (Sessions.Items.OfType<SessionRow>().FirstOrDefault() is { } first)
            await OpenAsync(first.Session.Id);
    }

    private async void SignOut(object sender, RoutedEventArgs args)
        => await GuardedAsync(async () =>
        {
            if (!await MayLeaveAsync()) return;
            resume = null;
            await DisconnectAsync();
        });

    private async Task DisconnectAsync()
    {
        await ReleaseShellAsync();
        var previous = connection;
        timer.Stop();
        connection = null;
        Renewal.IsOpen = false;
        PairHeader.Text = "Connect a workspace";
        Forget.Visibility = Visibility.Collapsed;
        access = null;
        sessions = [];
        navigator.Load(null);
        Archived.IsChecked = false;
        Project.ItemsSource = null;
        ModelPicker.ItemsSource = null;
        detail = null;
        lastTurn = null;
        lastRoutine = null;
        Target.ItemsSource = Sessions.ItemsSource = null;
        Search.Text = ServerName.Text = Ticket.Password = "";
        Workspace.Visibility = Disconnect.Visibility = Menu.Visibility = Visibility.Collapsed;
        Entry.Visibility = Visibility.Visible;
        ResetWorkspace();
        Render();
        if (previous != null && !await RevokeAsync(previous))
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

    private async Task GuardedAsync(Func<Task> operation)
    {
        if (busy || closed) return;
        Feedback.IsOpen = false;
        SetBusy(true);
        try
        {
            await operation();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException
            or GaiaApiException or InvalidDataException or ArgumentException)
        {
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
                Warn("Access is unavailable. Check your endpoint and pair with a fresh code.");
            }
            else if (connection == null)
                Warn("Couldn’t connect. Check the HTTPS or loopback API endpoint and enter a fresh pairing code.");
            else if (resume != null)
            {
                await ExpireAsync();
                Warn("Restoring your workspace was interrupted. Your drafts are still held in memory. Pair again to retry.");
            }
            else
            {
                requiresRefresh = true;
                Warn(error switch
                {
                    GaiaApiException { StatusCode: HttpStatusCode.Conflict } =>
                        "This workspace changed. Copy any unsaved edits and refresh before continuing.",
                    GaiaApiException { StatusCode: HttpStatusCode.ServiceUnavailable }
                        when HasLocalWorktree || detail == null && Target.SelectedItem is CodeTarget { Local: true } =>
                        "The local workspace is unavailable. Check the paired agent and its grant, then refresh before trying again.",
                    _ => "The result could not be confirmed. Refresh before taking another action."
                });
            }
        }
        finally
        {
            if (!closed) SetBusy(false);
        }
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
        Renew.IsEnabled = Forget.IsEnabled = Ticket.IsEnabled = ConnectButton.IsEnabled = Refresh.IsEnabled = Disconnect.IsEnabled =
            Sessions.IsEnabled = Create.IsEnabled = !value;
        Archived.IsEnabled = Project.IsEnabled = Pin.IsEnabled = Move.IsEnabled = Scope.IsEnabled = Patch.IsEnabled =
            SidePane.IsHitTestVisible = !value;
        UpdateControls();
    }

    private void UpdateControls()
    {
        bool available = !busy && !requiresRefresh;
        RoutinesButton.IsEnabled = available;
        HostedChecks.IsEnabled = !busy;
        bool discoverable = available && !dirty;
        bool interactive = Interactive;
        Stop.IsEnabled = Rerun.IsEnabled = Target.IsEnabled = ModelPicker.IsEnabled = Prompt.IsEnabled = Comment.IsEnabled =
            Commit.IsEnabled = Push.IsEnabled = ShowReview.IsEnabled = discoverable;
        Recover.IsEnabled = InspectRetained.IsEnabled = Archive.IsEnabled = Worktree.IsEnabled = CheckWorkspace.IsEnabled = discoverable;
        Commit.IsEnabled = Push.IsEnabled = discoverable && !stale;
        UpdateSubmitButtons();
        View.IsEnabled = !busy && !dirty;
        UpdateFileControls(interactive && discoverable);
        Execute.IsEnabled = Command.IsEnabled = CanUseTerminal && discoverable;
        Source.IsReadOnly = stale || !interactive || opened == null || !available;
        Save.IsEnabled = !stale && available && interactive && dirty;
        Discard.IsEnabled = dirty && !busy;
        UpdateTerminal();
    }

    private void DraftChanged(object sender, TextChangedEventArgs args) => UpdateSubmitButtons();

    private void UpdateSubmitButtons()
    {
        if (Send == null || SendComment == null || Prompt == null || Comment == null) return;
        var enabled = !busy && !requiresRefresh && !dirty;
        Send.IsEnabled = enabled && !string.IsNullOrWhiteSpace(Prompt.Text) &&
            (detail == null ? Target.SelectedItem is CodeTarget : detail.CanContinue || detail.CanQueue);
        SendComment.IsEnabled = enabled && !string.IsNullOrWhiteSpace(Comment.Text);
    }

    private async void Reload(object sender, RoutedEventArgs args) => await GuardedAsync(RefreshWorkspaceAsync);

    private async Task RefreshWorkspaceAsync()
    {
        if (connection == null) return;
        if (dirty && !await ConfirmAsync("Reload the file?", "This discards unsaved file edits. Message drafts are kept.", "Reload")) return;
        var next = await connection.Sessions.RefreshCapabilitiesAsync();
        if (next?.CanReview != true)
        {
            await DisconnectAsync();
            Warn("Code is unavailable for this account.");
            return;
        }

        var list = await connection.Sessions.ListAsync();
        navigator.Load(next.Projects ? await connection.ProjectsAsync() : null);
        var selected = list.FirstOrDefault(item => item.Id == detail?.Id);
        access = next;
        sessions = list;
        RefreshProjects();
        var selectedTarget = (Target.SelectedItem as CodeTarget)?.Id;
        Target.ItemsSource = next.Targets;
        var previous = next.Targets?.FirstOrDefault(item => item.Id == selectedTarget);
        if (previous == null && detail == null && !string.IsNullOrWhiteSpace(Prompt.Text))
        {
            Target.SelectedItem = null;
            Warn("The selected repository is no longer available. Choose a repository for your draft.");
        }
        else Target.SelectedItem = previous ?? next.Targets?.FirstOrDefault();
        if (selected != null)
        {
            var nextDetail = await connection.Sessions.GetAsync(selected.Id);
            var changed = nextDetail.Version != detail!.Version;
            var previousScope = review.Scope;
            var path = opened?.Path;
            if (dirty || changed) ResetFiles();
            Accept(nextDetail);
            if (HasLocalWorktree && access.WorktreeStatus) await VerifyLocalAsync();
            if (previousScope != "branch" && review.Scope != previousScope && Scope.Visibility == Visibility.Visible)
            {
                Scope.SelectedItem = ReviewModel.Scopes.First(item => item.Key == previousScope);
                await ReadScopeAsync(previousScope);
            }
            if (Interactive && View.SelectedItem == FilesTab && opened == null)
            {
                await LoadFilesAsync();
                if (path != null) await RestoreFileAsync(path);
            }
        }
        else if (detail != null)
        {
            await ReleaseShellAsync();
            ResetWorkspace();
            Warn("That session is no longer available.");
        }
        requiresRefresh = false;
        FilterSessions();
        Render();
    }

    private void Filter(object sender, TextChangedEventArgs args) => FilterSessions();

    private void FilterSessions()
    {
        if (Sessions == null) return;
        bool archived = Archived.IsChecked == true;
        var items = navigator.Sections(sessions, Search.Text, CurrentProject?.Id, access?.Archive == true ? archived : null).ToArray();
        SessionHeading.Text = items.Length == 0 ? "No matches" : archived ? $"{items.Length} archived" :
            items.Length == 1 ? "1 session" : $"{items.Length} sessions";
        if (Sessions.ItemsSource is not SessionRow[] prior || !prior.SequenceEqual(items)) Sessions.ItemsSource = items;
        var match = Sessions.Items.OfType<SessionRow>().FirstOrDefault(row => row.Session.Id == detail?.Id);
        Sessions.SelectedItem = match;
        if (match != null && !closed) Sessions.ScrollIntoView(match);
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
        UpdateSubmitButtons();
        if (TargetDescription != null)
            TargetDescription.Text = Target.SelectedItem switch
            {
                CodeTarget { Local: true } => "Review the base commit before starting. Uncommitted changes stay in the original checkout.",
                CodeTarget => "A managed checkout keeps this session separate from the base branch.",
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
            else FilterSessions();
        });
    }

    private async Task OpenAsync(string id)
    {
        var next = await connection!.Sessions.GetAsync(id);
        if (shellSession != id) await ReleaseShellAsync();
        ResetWorkspace();
        Accept(next);
        await VerifyLocalAsync();
        if (narrow) Workspace.IsPaneOpen = false;
    }

    private void ResetWorkspace()
    {
        opened = null;
        detail = null;
        ResetLocalStatus();
        Sessions.SelectedItem = null;
        dirty = false;
        requiresRefresh = false;
        Output.Text = Command.Text = Prompt.Text = Comment.Text = Source.Text = FileStatus.Text = ShellState.Text = "";
        ClearListing();
        sideRequest++;
        sidePending = false;
        Question.IsEnabled = true;
        SideTranscript.Text = Question.Text = "";
        expanded = false;
        paneOpen = true;
        View.SelectedItem = View.Items[0];
        Scope.SelectedIndex = 0;
    }

    private void Accept(CodeSession snapshot)
    {
        if (sessions.Any(item => item.Id == snapshot.Id && item.Version > snapshot.Version))
            throw new InvalidDataException("Stale session.");

        if (Archived.IsChecked == true && !navigator.IsArchived(snapshot))
            Archived.IsChecked = false;
        if (detail == null || snapshot.Id != detail.Id || detail.Version != snapshot.Version) ResetLocalStatus();
        detail = snapshot;
        sessions = sessions.Where(item => item.Id != snapshot.Id)
            .Append(snapshot with { Review = null, Comments = null, Message = null, History = null })
            .OrderByDescending(item => item.UpdatedAt).ToArray();
        FilterSessions();
        Render();
    }

    private void ModelSelected(object sender, SelectionChangedEventArgs args)
    {
        if (!rendering && ModelName != null)
            ModelName.Text = ModelPicker.SelectedItem as string ?? access?.Model ?? "Server default";
    }

    private (string, long)? priorReview;

    private void Render()
    {
        rendering = true;
        var live = detail;
        bool create = access?.CanCreate == true && access.Targets?.Length > 0;
        bool interactive = Interactive;
        ThreadTitle.Text = live?.Repository ?? (create ? "New session" : "Choose a session");
        var turns = (live?.History ?? []).OfType<CodeTurn>().ToArray();
        History.ItemsSource = turns.SkipLast(1).ToArray();
        History.Visibility = Show(turns.Length > 1);
        TitleText.Text = turns.LastOrDefault()?.Prompt ?? live?.Title ?? "";
        TurnSummary.Text = turns.LastOrDefault()?.Summary ?? "";
        TurnSummary.Visibility = Show(TurnSummary.Text.Length > 0 && TurnSummary.Text != live?.Message);
        var chosen = modelChoice.Resolve(access, live, ModelPicker.SelectedItem as string);
        var choices = access?.ModelChoices ?? [];
        ModelPicker.Visibility = Show(access?.CanChooseModel(live) == true);
        if (ModelPicker.ItemsSource is not string[] prior || !prior.SequenceEqual(choices)) ModelPicker.ItemsSource = choices;
        ModelPicker.SelectedItem = chosen;
        ModelName.Visibility = Show(ModelPicker.Visibility == Visibility.Collapsed);
        CheckWorkspace.Visibility = Show(HasLocalWorktree && access?.WorktreeStatus == true);
        Queued.Visibility = Show(live?.QueuedPrompt != null);
        Queued.Text = live?.QueuedPrompt == null ? "" : $"Queued · {live.QueuedModel ?? live.Model}\n{live.QueuedPrompt}";
        Worktree.Visibility = Show(HasLocalWorktree);
        ModelName.Text = live?.Model ?? chosen ?? access?.Model ?? "Server default";
        Conversation.Visibility = Show(live != null);
        SideTab.Visibility = Show(live != null && access?.SideChat == true);
        RefreshPinButtons();
        Context.Text = live == null ? "" : $"{live.Repository}  /  {live.Branch}   ·   {live.Host}   ·   {live.Model}   ·   {live.StateLabel}";
        Create.Visibility = Show(create);
        RoutinesButton.Visibility = Show(access?.CanRunRoutines == true);
        HostedChecks.Visibility = Show(access?.CanInspectCi(live) == true);
        StartPanel.Visibility = Show(create && live == null);
        LayoutPanes();
        FilesTab.Visibility = Show(interactive);
        TerminalTab.Visibility = Show(CanUseTerminal);
        if ((!interactive && View.SelectedItem?.Text == "Files") || (!CanUseTerminal && View.SelectedItem?.Text == "Terminal"))
            View.SelectedItem = View.Items[0];
        Summary.Text = live?.Message ?? "";
        if (live == null || live.Review == null || priorReview != (live.Id, live.Version))
        {
            ResetReview(live);
            priorReview = live == null ? null : (live.Id, live.Version);
        }
        Prompt.PlaceholderText = live == null ? "Describe a task…" : live.CanQueue ? "Queue one follow-up…" : "Request a follow-up…";
        Results.Text = live?.Review?.Checks is { Length: > 0 } results
            ? string.Join("\n\n", results.OfType<CodeCheck>().Select(check => $"{check.Name} · {check.Status}\n{check.Output}"))
            : "No checks reported.";
        Discussion.Text = string.Join("\n\n", (live?.Comments ?? []).OfType<CodeComment>()
            .Select(comment => $"{comment.Path} {comment.Line}\n{comment.Body}".Trim()));
        Discussion.Visibility = Show(Discussion.Text.Length > 0);
        CommentForm.Visibility = Show(access?.Allows(live, "comment") == true);
        InspectRetained.Visibility = Show(access?.Allows(live, "snapshot") == true);
        Recover.Visibility = Show(access?.Allows(live, "recover") == true);
        Rerun.Visibility = Show(access?.Allows(live, "rerun") == true);
        Commit.Visibility = Show(access?.Allows(live, "commit") == true);
        Push.Visibility = Show(live?.Github != true && access?.Allows(live, "push") == true);
        Send.Visibility = Show(live == null ? create : live.CanContinue || live.CanQueue);
        Send.Content = live == null ? "Start" : live.CanQueue ? "Queue" : "Send";
        Stop.Visibility = Show(live?.CanStop == true);
        Prompt.Visibility = Send.Visibility;
        rendering = false;
        UpdateSubmitButtons();
        DisplayPanel();
    }

    private void DisplayPanel()
    {
        var active = View.SelectedItem?.Text;
        Review.Visibility = Show(active == "Review");
        Checks.Visibility = Show(active == "Checks");
        Editor.Visibility = Show(active == "Files");
        Terminal.Visibility = Show(active == "Terminal");
        SidePane.Visibility = Show(active == "Ask");
        UpdateTerminal();
        Composer.Visibility = Show(access?.CanCreate == true && (detail == null ? access.Targets?.Length > 0 :
            detail.CanContinue || detail.CanStop));
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
