#if GAIA_SMOKE
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string TestingPath = "docs/testing.md";
    private const string StagedScope = "staged";
    private static bool SmokeCapture => Environment.GetEnvironmentVariable("GAIA_SMOKE_CAPTURE") == "1";

    // Isolate loopback fixtures from the normal account's drafts and settings.
    internal Workbench(string fixture, bool simulatedPlayback = false) : this()
    {
        var root = Path.Combine(AppContext.BaseDirectory, fixture + "-fixture");
        drafts = new(Path.Combine(root, "Drafts"), new UserProtection());
#if GAIA_TRUSTED_DEVICES
        pcName = "Windows QA " + fixture[..Math.Min(fixture.Length, 46)];
        devices = new(Path.Combine(root, "Device"), new UserProtection());
#endif
        preferences = new(Path.Combine(root, "Preferences"));
        trayStore = new(Path.Combine(root, "tray.txt"));
        if (simulatedPlayback)
            playback = new((clip, token) =>
            {
                using var stream = new MemoryStream(clip.Audio, writable: false);
                using var wav = new NAudio.Wave.WaveFileReader(stream);
                return Task.Delay(wav.TotalTime, token);
            });
    }

    internal async Task VerifyEntryAsync()
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1280, 790));
        AppWindow.Show(false);
        await CaptureAsync("pair-dark", ElementTheme.Dark);
        await CaptureDialogAsync("agent-status", () => InspectTray(this, new RoutedEventArgs()));
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 500, 735));
        await CaptureAsync("pair-light", ElementTheme.Light);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 375, 540));
        await CaptureAsync("pair-compact", ElementTheme.Light);
        Ensure(Grid.GetColumnSpan((Button)LocalActions.Children[0]) == 2);

        Endpoint.Text = "http://127.0.0.1:1";
        Ticket.Password = "sample";
        Pair(ConnectButton, new RoutedEventArgs());
        Ensure(Feedback.IsOpen && Feedback.Message.Contains("/api/v1", StringComparison.Ordinal));
        Ensure(Ticket.Password == "sample");

        Endpoint.Text += "/api/v1";
        Ticket.Password = string.Empty;
        Pair(ConnectButton, new RoutedEventArgs());
        Ensure(Feedback.Message.Contains("one-time code", StringComparison.Ordinal));
    }

    // A loopback integration fixture can issue a grant after startup without
    // putting the single-use value in process arguments or the environment.
    private static async Task<string> ReadFixturePairAsync(string name)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await using var pipe = new System.IO.Pipes.NamedPipeServerStream(name,
            System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte,
            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly |
            System.IO.Pipes.PipeOptions.FirstPipeInstance);
        await pipe.WaitForConnectionAsync(timeout.Token);
        using var reader = new StreamReader(pipe);
        return await reader.ReadLineAsync(timeout.Token) ?? throw new EndOfStreamException();
    }

    private static async Task VerifyRequestLifetimeAsync()
    {
        var paging = new WorkbenchOperation();
        var saving = new WorkbenchOperation();
        using var save = saving.Start();
        WorkbenchOperation.Request replacement;
        using (var first = paging.Start())
        {
            replacement = paging.Replace(out var cancellation);
            await cancellation;
            Ensure(first.Token.IsCancellationRequested && !first.IsCurrent);
        }

        using (replacement)
        {
            Ensure(paging.IsPending && replacement.IsCurrent && !replacement.Token.IsCancellationRequested);
            paging.Reset();
            Ensure(!paging.IsPending && !replacement.IsCurrent && replacement.Token.IsCancellationRequested);
        }

        Ensure(save.IsCurrent && !save.Token.IsCancellationRequested);
        Ensure(save.Finish() && !saving.IsPending);
    }

    internal async Task VerifyCheckStatesAsync()
    {
        await VerifyRequestLifetimeAsync();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1380, 900));
        AppWindow.Show(false);
        access = new(true, 1, false, true, [new("demo", "Calendar", "main", "QA")], ["rerun"]);
        Entry.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
        var task = new CodeSession("demo", "Update calendar styles", "Calendar", "main", "QA",
            "Review", "review", 1, DateTimeOffset.UtcNow, TargetId: "demo");
        void ShowResult(string expected, params CodeCheck[] checks)
        {
            task = task with { Version = task.Version + 1, Review = new($"layout-{task.Version}", "", false, checks) };
            Accept(task);
            UpdateControls();
            Ensure(CheckHeading.Text == expected && OutputHeading.Text == expected && CheckCard.Visibility == Visibility.Visible);
        }
        ShowResult("Workspace checks passed", new CodeCheck("Layout", "passed", "12 passed"));
        Ensure(CheckAdvice.Visibility == Visibility.Collapsed);
        await VerifyRevisionActionsAsync();
        task = task with { Version = task.Version + 1, Review = task.Review! with { Truncated = true } };
        Accept(task);
        UpdateControls();
        Ensure(CheckAdvice.Visibility == Visibility.Visible);
        ShowResult("Workspace checks incomplete", new CodeCheck("Layout", "unknown", null));
        Ensure(CheckAdvice.Visibility == Visibility.Visible);
        ShowResult("Workspace checks failed", new CodeCheck("Unit", "passed", "12 passed"), new CodeCheck("Layout", "failed", "Phone layout overflows by 32px"));
        await Task.Delay(400);
        OpenCheckOutput(ViewOutput, new RoutedEventArgs());
        await CaptureAsync("checks-failed", ElementTheme.Dark);
        Ensure(Checks.Visibility == Visibility.Visible && Results.Text.StartsWith("Layout · failed"));
        ShowResult("No test results");
        await CaptureAsync("checks-missing", ElementTheme.Light);
        Ensure(RunFromChecks.Content as string == "Run checks" && ViewOutput.Visibility == Visibility.Collapsed && Results.Text == "");
        Ensure(connection == null);
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GUTTERS") == "1")
        {
            OpenPane(ShowReview, new RoutedEventArgs());
            await VerifyGuttersAsync();
        }
        await VerifyReasoningLifetimeAsync(task);
        ResetWorkspace();
        ViewModel.Disconnect();
        await VerifySessionUpdatesAsync();
        await VerifyToolActivityAsync();
        await VerifyReasoningAsync();
        await VerifyApprovalAsync();
    }

    internal async Task<string> VerifyLiveAsync()
    {
        var code = Environment.GetEnvironmentVariable("GAIA_SMOKE_PAIR")!;
        Environment.SetEnvironmentVariable("GAIA_SMOKE_PAIR", null);
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
        var id = Environment.GetEnvironmentVariable("GAIA_SMOKE_SESSION")!;
        if (!endpoint.IsLoopback) throw new InvalidDataException();

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PIPE") is { Length: > 0 } pipeName)
            code = await ReadFixturePairAsync(pipeName);

        var proof = "pair, list, review";
        try
        {
            await ConnectAsync(endpoint, code);
            timer.Stop();
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_WORKFLOWS") == "1")
            {
                await VerifyWorkflowAsync();
                return proof + ", approved steps, independent checks, blocked dependent, refresh and cancellation";
            }
            Ensure(Workspace.Visibility == Visibility.Visible && sessions.Any(item => item.Id == id));
            var scenario = await VerifyConversationScenarioAsync(id) ?? await VerifyTaskScenarioAsync(id);
            if (scenario != null) return proof + scenario;

            proof += await VerifyCreateChoicesAsync(id);
            await OpenAsync(id);
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_REPAIR") is { Length: > 0 } name)
            {
                var repair = await VerifyRepairAsync(endpoint, id, name);
                proof += repair.Proof;
                if (repair.Denied) return proof;
            }

            proof += await VerifyFollowUpSelectionAsync(id);
            proof += await VerifyLocalTargetAsync(id);
            proof += await VerifyLiveReviewAsync(id);
            if (SmokeCapture)
                proof += await VerifyReviewCaptureAsync();

            var path = await VerifyLiveEditorAsync();
            proof += ", files and native editor";
            proof += await VerifyLiveCommandsAsync(id, path);
        }
        finally
        {
            await DisconnectAsync();
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LIVE_APP") == "1")
            {
                Ensure(connection == null && !timer.IsEnabled && !viewportTimer.IsEnabled && !shellTimer.IsEnabled);
                RecordAppUsage("disconnected", 0);
            }
        }

        Ensure(connection == null && Workspace.Visibility == Visibility.Collapsed && sessions.Length == 0);
        return proof + ", disconnect";
    }

    private async Task<string?> VerifyConversationScenarioAsync(string id)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_STEER") == "live")
        {
            await catalogLoad!;
            await GuardedAsync(() => OpenAsync(id));
            await VerifyRemoteSteeringAsync(id);
            return ", active task steered once, final report and persisted receipt";
        }

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GROUPED") == "spoken-choices")
        {
            await OpenAsync(id);
            return await VerifySpokenGroupAsync(id);
        }

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GROUPED") == "calendar-choices")
        {
            await OpenAsync(id);
            await VerifyRemoteGroupAsync(id);
            return ", grouped choices, saved answers, one submission and confirmed task history";
        }

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_VOICE_PROVIDER") is { Length: > 0 } voiceModel)
        {
            await OpenAsync(id);
            return await VerifyProviderCallAsync(id, voiceModel);
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_TOOL_APPROVAL") == "read-hello-once")
        {
            await OpenAsync(id);
            await VerifyHelloApprovalAsync();
            return ", low effort, reviewed one synthetic hello.js read and received the result";
        }
        return null;
    }

    private async Task<string?> VerifyTaskScenarioAsync(string id)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LIVE_APP") == "1")
        {
            await OpenAsync(id);
            var loseClickReply = Environment.GetEnvironmentVariable("GAIA_SMOKE_LOST_CLICK") == "1";
            await VerifyLiveAppAsync(loseClickReply);
            if (loseClickReply)
                return ", real browser click with simulated lost response, reconnect, one capture and no replay";
            return ", Markdown link, HTML preview, run app, click, type, keys, first navigation, history, " +
                "pane switches, scroll, refresh, stop, document close, renderer cleanup and session reentry";
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PREVIEW") == "1")
        {
            var proof = "";
            await OpenAsync(id);
            await VerifyDocumentPreviewAsync();
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_DOCUMENTS") == "1")
            {
                await VerifyManyDocumentsAsync();
                proof += ", twelve independent drafts, open file search, active save and restore, unsaved preview recovery";
            }
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_RENDERER") == "1")
            {
                await VerifyDocumentRendererAsync();
                proof += ", heading links, HTML anchors, large Markdown rendering and renderer reuse";
            }
            return proof + ", static Markdown and styled HTML, relative link, compact mode, copy, editing and protected tab recovery";
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_MATRIX") is { Length: > 0 } selection)
        {
            await OpenAsync(id);
            await VerifyDebuggerMatrixAsync(selection);
            return ", debugger adapter matrix and explicit shutdown";
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GITSTRESS") == "1")
        {
            await OpenAsync(id);
            await VerifyBranchReplayAsync();
            return ", rename and binary conflicts, two commits replayed, edits retained and rechecked";
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GROUPS") == "1")
        {
            await VerifyCheckGroupsAsync();
            return ", native group run, refresh, resume without duplicate requests and forget";
        }
        return null;
    }

    private async Task<string> VerifyCreateChoicesAsync(string id)
    {
        var proof = "";
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LINKED_READ") == "1")
        {
            await VerifyLinkedReadAsync(id);
            proof += ", live linked pair and independent review reads";
        }
        if (access is { CanCreate: true } grant && grant.GetModelChoices() is { Length: > 1 } models)
        {
            ResetWorkspace();
            Render();
            Ensure(ModelPicker.Visibility == Visibility.Visible && (string?)ModelPicker.SelectedItem == grant.SelectModel(null));
            if (grant.Targets?.FirstOrDefault(item => item.Local) is { } local)
            {
                Target.SelectedItem = local;
                Ensure(local.Caption.Contains(local.Host) && local.Caption.Contains(local.Branch));

                Ensure(local.Host.StartsWith("Local Agent · ", StringComparison.Ordinal));
                proof += ", local target selection";
            }
            ModelPicker.SelectedItem = models.First(item => item != grant.Model);
            Ensure(Generation.Caption == ModelPicker.SelectedItem as string);
            if (SmokeCapture)
            {
                AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1220, 780));
                AppWindow.Show(false);
                await CaptureAsync("windows-create", ElementTheme.Dark);
                AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 385, 330));
                await CaptureAsync("windows-create-compact", ElementTheme.Light);
                Ensure(ComposerViewport.ScrollableHeight > 0);
                ComposerViewport.ChangeView(null, ComposerViewport.ScrollableHeight, null, true);
                await CaptureAsync("windows-create-bottom", ElementTheme.Light);
                var sendTop = Send.TransformToVisual(ComposerViewport).TransformPoint(default).Y;
                Ensure(sendTop >= 0 && sendTop + Send.ActualHeight <= ComposerViewport.ActualHeight + 1);
                AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1220, 780));
            }
            proof += ", model choices";
        }
        return proof;
    }

    private async Task<(string Proof, bool Denied)> VerifyRepairAsync(Uri endpoint, string id, string name)
    {
        var proof = "";
        Environment.SetEnvironmentVariable("GAIA_SMOKE_REPAIR", null);
        var interrupted = Environment.GetEnvironmentVariable("GAIA_SMOKE_REPAIR_INTERRUPTED") == "1";
        Prompt.Text = "Private unsent re-pair draft";
        if (interrupted)
        {
            await ReadFileAsync(TestingPath);
            Ensure(opened != null && !dirty);
            Source.Text += "Private unsaved editor draft";
            MeasureEdit();
            Ensure(dirty);
        }
        await GuardedAsync(ExpireAsync);
        Ensure(connection == null && resume != null && !Endpoint.IsEnabled &&
            Workspace.Visibility == Visibility.Collapsed && Prompt.Text.Length == 0 && Source.Text.Length == 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await using var input = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous |
            System.IO.Pipes.PipeOptions.CurrentUserOnly | System.IO.Pipes.PipeOptions.FirstPipeInstance);
        await input.WaitForConnectionAsync(timeout.Token);
        using var reader = new StreamReader(input);
        var replacement = await reader.ReadLineAsync(timeout.Token) ?? throw new InvalidDataException();
        await GuardedAsync(() => ConnectAsync(endpoint, replacement));
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_REPAIR_DENIED") == "1")
        {
            Ensure(connection == null && resume == null && Endpoint.IsEnabled && Forget.Visibility == Visibility.Collapsed &&
                Workspace.Visibility == Visibility.Collapsed && Prompt.Text.Length == 0 && Source.Text.Length == 0 &&
                opened == null && detail == null && sessions.Length == 0);
            return (", denied re-pair cleared suspended drafts and private workspace", true);
        }
        if (interrupted)
        {
            Ensure(connection == null && resume?.File?.Path == TestingPath && !Endpoint.IsEnabled &&
                Forget.Visibility == Visibility.Visible && Workspace.Visibility == Visibility.Collapsed &&
                Prompt.Text.Length == 0 && Source.Text.Length == 0);
            await input.WriteAsync(new byte[] { 1 }, timeout.Token);
            var retry = await reader.ReadLineAsync(timeout.Token) ?? throw new InvalidDataException();
            await GuardedAsync(() => ConnectAsync(endpoint, retry));
            Ensure(dirty && opened?.Path == TestingPath && Source.Text.EndsWith("Private unsaved editor draft"));
            Source.Text = opened!.Content;
            MeasureEdit();
            Ensure(!dirty);
            View.SelectedItem = View.Items[0];
            proof += ", interrupted re-pair, unsaved editor draft recovered without writes";
        }
        timer.Stop();
        Ensure(resume == null && detail?.Id == id && Prompt.Text == "Private unsent re-pair draft");
        Prompt.Text = "";
        proof += ", forced expiry, authorized resume and prompt recovery";
        return (proof, false);
    }

    private async Task<string> VerifyFollowUpSelectionAsync(string id)
    {
        var proof = "";
        if (access?.CanChooseModel(detail) == true)
        {
            Ensure(ModelPicker.Visibility == Visibility.Visible && (string?)ModelPicker.SelectedItem == detail!.Model);
            var alternative = access.GetModelChoices().First(value => value != detail!.Model);
            ModelPicker.SelectedItem = alternative;
            Prompt.Text = "Draft, never submitted";
            await GuardedAsync(RefreshWorkspaceAsync);
            Ensure((string?)ModelPicker.SelectedItem == alternative && Prompt.Text == "Draft, never submitted");
            ModelPicker.SelectedItem = detail!.Model;
            Prompt.Text = "";
            proof += ", follow-up choices, preserved draft and selection";
        }
        else Ensure(ModelPicker.Visibility == Visibility.Collapsed);
        Ensure(detail?.Id == id && detail.State == "review" && Summary.Text == (detail.Message ?? ""));
        Ensure(Interactive && View.Items.Count >= 4);
        return proof;
    }

    private async Task<string> VerifyLocalTargetAsync(string id)
    {
        if (access!.Targets?.FirstOrDefault(item => item.Id == detail!.TargetId) is not { Local: true } localTarget)
            return "";

        var proof = "";
        var snapshot = await connection!.RepositoryStatusAsync(localTarget.Id);
        Ensure(DescribeBranch(localTarget, snapshot, access.Model, null, null).Contains(snapshot.Base));
        var named = DescribeBranch(localTarget, snapshot, access.Model, "isolated", "feature/example");
        Ensure(named.Contains("feature/example") && named.Contains(AgentWorkspaceChoice.From("isolated").Explain(true)));
        Ensure(FilesTab.Visibility == Visibility.Visible && TerminalTab.Visibility == Visibility.Collapsed);
        Ensure(!CanUseTerminal && !SupportsShell);
        Ensure(HasLocalWorktree && Worktree.Visibility == Visibility.Visible);
        if (access.WorktreeStatus)
        {
            Ensure(!stale && CheckWorkspace.Visibility == Visibility.Visible && !WorkspaceWarning.IsOpen);
            SetWorkspaceStatus(false);
            Ensure(stale && WorkspaceWarning.IsOpen && !Commit.IsEnabled && !Save.IsEnabled);
            SetWorkspaceStatus(null);
            Ensure(stale && WorkspaceWarning.Title.Contains("unavailable") && WorkspaceWarning.IsOpen);
            await ReadStatusAsync(connection, detail!);
            Ensure(!stale && !WorkspaceWarning.IsOpen && !retryRead.Pending);
            proof += ", synthetic changed/offline and live recheck";
        }
        var location = await connection.WorktreeLocationAsync(id);
        Ensure(!string.IsNullOrWhiteSpace(location.Directory));
        proof += ", local session, base, location and allowed controls";
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LOCAL_SCOPES") == "1")
        {
            await VerifyLocalScopesAsync();
            proof += ", all six local review scopes";
        }
        return proof;
    }

    private async Task VerifyLocalScopesAsync()
    {
        SetBusy(true);
        try
        {
            foreach (var scope in ViewModels.ReviewViewModel.Scopes)
            {
                Scope.SelectedItem = scope;
                await ReadScopeAsync(scope.Key);
                Ensure(review.Scope == scope.Key);
                if (scope.Key is "committed" or StagedScope)
                    Ensure(review.Files.Length == 0);
                else
                {
                    Ensure(review.Files.Length == 2);
                    Ensure(review.Files.Single(file => file.Path == "docs/local-guide.md").Gutters == CodeGutters.After);
                    Ensure(review.Files.Single(file => file.Path == TestingPath).Gutters == CodeGutters.Both);
                }
            }
        }
        finally
        {
            ResetReview(detail);
            SetBusy(false);
        }
    }

    private async Task<string> VerifyLiveReviewAsync(string id)
    {
        var proof = "";
        Ensure(detail?.Review != null && review.Revision == detail.Review.Revision);
        Ensure(Results.Text.Length > 0 || ViewModel.Conversation.Checks.Outcome == GaiaCode.ViewModels.CheckOutcome.Missing);
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_DIALOGS") == "1")
        {
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1220, 800));
            AppWindow.Show(false);
            await CaptureDialogAsync("windows-new-project", () => CreateProject(this, new RoutedEventArgs()));
            await CaptureDialogAsync("windows-move", () => MoveCurrent(this, new RoutedEventArgs()));
            await CaptureDialogAsync("windows-routines", () => RoutinesClick(this, new RoutedEventArgs()));
            await CaptureDialogAsync("windows-commit", () => CommitClick(this, new RoutedEventArgs()));
            proof += ", canceled dialogs";
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_ARCHIVE") == "1")
        {
            await VerifyArchiveAsync(id);
            proof += ", archive and restore";
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_V3") == "1")
        {
            await VerifyReviewAsync(id);
            proof += ", projects, pins, six scopes (including legacy fallback), fold, stage and unstage, read side discussion";
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SIDE") == "1") proof += ", side question answered";
        }
        return proof;
    }

    private async Task VerifyArchiveAsync(string id)
    {
        Ensure(access is { Projects: true, Archive: true } && !navigator.IsArchived(detail!));
        Ensure(Archive.Visibility == Visibility.Visible);
        await ArchiveCurrentAsync();
        try
        {
            if (SmokeCapture)
                await CaptureAsync("windows-archive", ElementTheme.Dark);
            Ensure(Archived.IsChecked == true && (string)Archive.Content == "Restore");
            Ensure(navigator.IsArchived(detail!) && Sessions.SelectedItem != null);
            Ensure(!navigator.Filter(sessions, "", null).Any(item => item.Session.Id == id));
        }
        finally
        {
            if (navigator.IsArchived(detail!)) await ArchiveCurrentAsync();
        }
        Ensure(!navigator.IsArchived(detail!) && Archived.IsChecked == false && Sessions.SelectedItem != null);
    }

    private async Task<string> VerifyReviewCaptureAsync()
    {
        var proof = "";
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1550, 880));
        AppWindow.Show(false);
        await CaptureAsync("windows-review", ElementTheme.Dark);
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LAYOUT") == "1")
            await VerifyLayoutAsync();
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GUTTERS") == "1")
        {
            await VerifyGuttersAsync();
            proof += ", added/deleted/mixed gutter fixture";
        }
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GRANT_FORM") == "1")
        {
            await VerifyGrantFormAsync();
            proof += ", native grant/revoke forms";
        }
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 510, 720));
        await CaptureAsync("windows-review-narrow", ElementTheme.Light);
        return proof;
    }

    private async Task VerifyGuttersAsync()
    {
        ApplyReview(new("test", """
            diff --git a/added.txt b/added.txt
            --- /dev/null
            +++ b/added.txt
            @@ -0,0 +1,2 @@
            +First line
            +Second line
            diff --git a/removed.txt b/removed.txt
            --- a/removed.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -Removed line
            diff --git a/shared.txt b/shared.txt
            @@ -12,2 +100000,2 @@
             Context
            -    Old line
            +    New line
            """, false, [], [new("added.txt", "A"), new("removed.txt", "D"), new("shared.txt", "M")]), "branch");
        Ensure(review.Files[0].Gutters == CodeGutters.After && review.Files[1].Gutters == CodeGutters.Before &&
               review.Files[2].Gutters == CodeGutters.Both);
        expanded = true;
        LayoutPanes();
        await CaptureAsync("windows-gutters-test", ElementTheme.Dark);
        VerifyUnifiedNumbers();
        var size = AppWindow.ClientSize;
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(420 * scale), (int)(670 * scale)));
        await CaptureAsync("windows-gutters-compact", ElementTheme.Light);
        VerifyUnifiedNumbers();
        AppWindow.ResizeClient(size);
        await Task.Delay(200);
        SplitDiff.IsChecked = true;
        UpdateDiff();
        await CaptureAsync("windows-words-test", ElementTheme.Dark);
        Ensure(Patch.SplitCount == 2);
        SplitDiff.IsChecked = false;
        UpdateDiff();
        FileJump.Flyout.ShowAt(FileJump);
        var panel = (FrameworkElement)((Flyout)FileJump.Flyout).Content;
        for (int frame = 0; frame < 60 && (!panel.IsLoaded || panel.ActualWidth <= 0 || !JumpList.IsLoaded); frame++)
            await Task.Delay(50);

        Ensure(JumpList.Items.Count == 3 && JumpList.IsLoaded);
        await RenderProofAsync("windows-paths-test", panel, popup: true);
        PathFilter.Text = "SHARED";
        await Task.Delay(150);
        Ensure(JumpList.Items.Count == 1);
        PathFilter.Text = "no-such-file";
        await Task.Delay(150);
        Ensure(JumpList.Items.Count == 0 && NoFiles.Visibility == Visibility.Visible);
        PathFilter.Text = "";
        await Task.Delay(150);
        Ensure(JumpList.Items.Count == 3);
        FileJump.Flyout.Hide();
        expanded = false;
        LayoutPanes();
        ResetReview(detail);
    }

    private void VerifyUnifiedNumbers()
    {
        var text = Descendants<TextBlock>(Patch).ToArray();
        var old = text.Single(item => AutomationProperties.GetName(item) == "Removed line 13");
        var added = text.Single(item => AutomationProperties.GetName(item) == "Added line 100001");
        var context = text.Single(item => AutomationProperties.GetName(item) == "Line 100000, previously 12");
        Ensure(Patch.SplitCount == 0 && old.Text == "13" && added.Text == "100001" && context.Text == "100000");
        Ensure(!added.IsTextTrimmed);
        Ensure(added.MinWidth >= 36 && Math.Abs(old.MinWidth - added.MinWidth) < 1);

        var code = text.Where(item => item.Text is "    Old line" or "    New line" or "Context" or "First line").ToArray();
        Ensure(code.Length == 4 && code.All(item => item.IsTextSelectionEnabled));
        var positions = code.Select(item => item.TransformToVisual(Patch).TransformPoint(default).X).ToArray();
        Ensure(positions.Max() - positions.Min() < 1);
    }

    private async Task VerifyGrantFormAsync()
    {
        var form = new Controls.RepositoryAccess(this);
        var prompt = GrantDialog(form);
        var pending = prompt.ShowAsync();
        try
        {
            Ensure(!form.Read().Revoke && form.Read().Validate() != null);
            await CaptureAsync("windows-grant", ElementTheme.Dark, prompt);
            var mode = (Microsoft.UI.Xaml.Controls.SelectorBar)form.FindName("Mode");
            mode.SelectedItem = mode.Items[1];
            Ensure(form.Read().Revoke && ((FrameworkElement)form.FindName("Grant")).Visibility == Visibility.Collapsed);
            await CaptureAsync("windows-revoke", ElementTheme.Light, prompt);
        }
        finally
        {
            prompt.Hide();
            await pending;
        }
    }

    private async Task<string> VerifyLiveEditorAsync()
    {
        View.SelectedItem = View.Items[1];
        Ensure(Checks.Visibility == Visibility.Visible);
        if (SmokeCapture)
        {
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1360, 840));
            await CaptureAsync("windows-checks", ElementTheme.Light);
        }
        await LoadFilesAsync();
        var files = Paths.ItemsSource as string[] ?? [];
        Ensure(files.Length > 0);
        var path = files.FirstOrDefault(file => file == TestingPath) ?? files[0];
        sourceMode.Add(path);
        await ReadFileAsync(path);
        Ensure(opened?.Path == path && !dirty);
        if (SmokeCapture)
        {
            SetBusy(true);
            View.SelectedItem = FilesTab;
            Paths.SelectedItem = path;
            SetBusy(false);
            DisplayPanel();
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1550, 880));
            await Task.Delay(250);
            expanded = true;
            LayoutPanes();
            FilePanel.IsPaneOpen = true;
            foreach (var node in FileTree.RootNodes.Where(item => item.Content is Models.FolderItem { Text: "docs" }))
            {
                node.IsExpanded = true;
            }
            await CaptureAsync("windows-editor", ElementTheme.Dark);
            await LineNumbers.TestScrollAsync(() => CaptureAsync("windows-scroll", ElementTheme.Dark));
        }
        return path;
    }

    private async Task<string> VerifyLiveCommandsAsync(string id, string path)
    {
        var proof = "";
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_MERGESAVE") == "1")
        {
            await VerifyFixtureMergeAsync();
            proof += ", merge save, local fixture commit, conflict resolution, rebase and checks";
        }

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SHELL") == "1")
        {
            await VerifyShellAsync();
            proof += ", interactive shell, state, interrupt, reconnect, explicit close";
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_DAP") == "1")
            {
                await CheckLiveBreakpointAsync();
                proof += ", live Node breakpoint, variable, step, stop";
            }
        }

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_WRITE") == "1")
        {
            await VerifyLiveSaveAsync(path);
            proof += ", guarded file save and restore";
        }

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_COMMAND") == "1")
        {
            View.SelectedItem = TerminalTab;
            Ensure(Terminal.Visibility == Visibility.Visible);
            await RunCommandAsync("node --version");
            Ensure(Output.Text.StartsWith("Exit code 0", StringComparison.Ordinal));
            proof += ", command";
        }

        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_RERUN") == "1")
        {
            Ensure(access!.Allows(detail, "rerun"));
            await ActAsync("rerun");
            Ensure(!requiresRefresh);
            for (int i = 0; i < 45 && detail!.InProgress; i++)
            {
                await Task.Delay(1000);
                Accept(await connection!.Sessions.GetAsync(id));
            }

            Ensure(detail is { State: "review" } && detail.Review?.Checks?.Any(check => check.Status == "passed") == true);
            proof += ", rerun";
        }
        return proof;
    }

    private async Task VerifyLiveSaveAsync(string path)
    {
        Ensure(path == TestingPath);
        var original = opened!.Content;
        try
        {
            Source.Text = original + "\n<!-- GAIA Windows acceptance -->\n";
            MeasureEdit();
            Ensure(dirty);
            await SaveFileAsync();
            Ensure(!dirty && opened.Content.Contains("<!-- GAIA Windows acceptance -->", StringComparison.Ordinal));
        }
        finally
        {
            if (opened != null && opened.Content == original + "\n<!-- GAIA Windows acceptance -->\n")
            {
                Source.Text = original;
                MeasureEdit();
                await SaveFileAsync();
            }
        }

        Ensure(opened.Content == original);
    }

    private async Task VerifyReviewAsync(string id)
    {
        Ensure(access is { ReviewScopes: true, SideChat: true, Projects: true } && CanStage);
        var api = connection!;
        await VerifyProjectAsync(api, id);

        SetBusy(true);
        try
        {
            foreach (var scope in ViewModels.ReviewViewModel.Scopes)
            {
                Scope.SelectedItem = scope;
                await ReadScopeAsync(scope.Key);
                Ensure(review.Scope == scope.Key && (review.Revision != null || scope.Key == "last"));
            }
            await ReadScopeAsync("unstaged");
            var path = review.Files.Single(file => file.Path == TestingPath).Path;
            Ensure(Patch.RowCount > review.Files.Length && (await api.DiffAsync(id, StagedScope)).Files?.Length == 0);
            Patch.FoldAll(true);
            Ensure(Patch.RowCount == review.Files.Length);
            Patch.FoldAll(false);
            var staged = await api.Sessions.ActAsync(Guid.NewGuid(), detail!, "stage", path: path);
            try
            {
                Accept(staged);
                await ReadScopeAsync(StagedScope);
                Ensure(review.Files.Any(file => file.Path == path));
                if (SmokeCapture)
                {
                    SetBusy(false);
                    await CaptureAsync("windows-staged", ElementTheme.Light);
                    SetBusy(true);
                }
            }
            finally
            {
                Accept(await api.Sessions.ActAsync(Guid.NewGuid(), staged, "unstage", path: path));
            }

            Ensure((await api.DiffAsync(id, StagedScope)).Files?.Length == 0);
            await LoadSideAsync();
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SIDE") == "1")
            {
                var version = detail!.Version;
                var question = "Which file changed in this revision? Please return only its repository path.";
                var response = await api.AskAsync(id, Guid.NewGuid(), question);
                RenderQuestions(response);
                if (SmokeCapture)
                {
                    View.SelectedItem = SideTab;
                    DisplayPanel();
                    SetBusy(false);
                    await CaptureAsync("windows-ask", ElementTheme.Dark);
                    SetBusy(true);
                    View.SelectedItem = View.Items[0];
                    DisplayPanel();
                }
                Ensure(response.Messages[^1].Answer.Contains(TestingPath, StringComparison.Ordinal));
                Ensure((await api.Sessions.GetAsync(id)).Version == version);
            }
            Scope.SelectedIndex = 0;
            await ReadScopeAsync("branch");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task VerifyProjectAsync(CodeConnection api, string id)
    {
        var store = await api.ProjectsAsync();
        var previous = store.Items.SingleOrDefault(item => item.SessionId == id);
        var unique = "Windows QA " + Guid.NewGuid().ToString("N")[..8];
        navigator.Load(store);
        RefreshProjects();
        await CaptureDialogAsync("create-project", () => InvokeButton(AddProject), dialog =>
        {
            var fields = (StackPanel)((ScrollViewer)dialog.Content).Content;
            fields.Children.OfType<TextBox>().Single().Text = unique;
        });
        store = await api.ProjectsAsync();
        var project = store.Projects.Single(item => item.Name == unique).Id;
        try
        {
            Ensure(CurrentProject?.Id == project && NewSessionProject.Text.Contains(unique));
            store = await api.RenameProjectAsync(store.Version, project, unique + " review");
            navigator.Load(store);
            RefreshProjects();
            InvokeButton(QuickPinProject);
            for (int attempt = 0; attempt < 60 && (busy || CurrentProject?.Pinned != true); attempt++)
                await Task.Delay(100);
            Ensure(!busy && CurrentProject?.Pinned == true);
            await CaptureDialogAsync("move-session", () => InvokeButton(Move), dialog =>
            {
                var options = (ComboBox)dialog.Content;
                options.SelectedItem = options.Items.OfType<ViewModels.ProjectChoice>().Single(item => item.Id == project);
            });
            Ensure(navigator.Find(id)?.ProjectId == project);

            // Use the same reviewed task to exercise automatic placement without
            // starting a second agent run or changing repository files.
            store = await api.AssignSessionAsync(navigator.Projects!.Version, id, null);
            navigator.Load(store);
            RefreshProjects();
            Ensure(navigator.Find(id)?.ProjectId == null && CurrentProject?.Id == project);
            await OrganizeNewSessionAsync(id, CurrentProject);
            Ensure(navigator.Find(id)?.ProjectId == project);
            await SetSessionPinAsync(id, true);
            // Re-read both pins from the paired backend before checking what the sidebar displays.
            store = await api.ProjectsAsync();
            Ensure(store.Items.Any(row => row.SessionId == id && row.Pinned && row.ProjectId == project));
            navigator.Load(store);
            RefreshProjects();
            Project.SelectedItem = Project.Items.OfType<ViewModels.ProjectChoice>().Single(item => item.Id == project);
            Ensure(QuickPinProject.Visibility == Visibility.Visible && ManageProject.Visibility == Visibility.Visible);
            Ensure(CurrentProject is { Pinned: true } && CurrentProject.Title == unique + " review");
            Ensure(Sessions.Items.Count == 1 && Sessions.SelectedItem is ViewModels.SessionRow { Pinned: true });
            if (SmokeCapture)
            {
                AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1450, 840));
                AppWindow.Show(false);
                await CaptureAsync("windows-project", ElementTheme.Dark);
                await CaptureDialogAsync("windows-new-project", () => CreateProject(AddProject, new()));
                await CaptureDialogAsync("windows-move", () => MoveCurrent(Move, new()));
            }
        }
        finally
        {
            store = await api.ProjectsAsync();
            store = await api.PinSessionAsync(store.Version, id, previous?.Pinned == true);
            store = await api.AssignSessionAsync(store.Version, id, previous?.ProjectId);
            store = await api.RemoveProjectAsync(store.Version, project);
            navigator.Load(store);
            RefreshProjects();
            Ensure(!store.Projects.Any(item => item.Id == project) && navigator.Find(id)?.ProjectId == previous?.ProjectId);
        }
    }

    private async Task VerifyShellAsync()
    {
        Ensure(SupportsShell);
        View.SelectedItem = TerminalTab;
        Ensure(Terminal.Visibility == Visibility.Visible);
        await ConsoleOperationAsync("open");
        Ensure(shell != null && !uncertain);
        var initial = shell!.Id;
        try
        {
            async Task SendAsync(string line)
            {
                Command.Text = line;
                await SubmitLineAsync();
                Ensure(!uncertain && shell != null);
            }

            await SendAsync("cd src");
            await SendAsync("export NUM=123");
            await ConsoleOperationAsync("open");
            Ensure(shell?.Id == initial && !uncertain);
            await SendAsync("pwd");
            await SendAsync("echo GAIA-$NUM");
            for (int i = 0; i < 6 && !Output.Text.Contains("GAIA-123"); i++) await Task.Delay(600);
            Ensure(Output.Text.Contains("/src") && Output.Text.Contains("GAIA-123"));
            await SendAsync("sleep 12");
            await Task.Delay(500);
            await ConsoleOperationAsync("interrupt");
            await Task.Delay(500);
            await SendAsync("echo AFTER-$NUM");
            for (int i = 0; i < 6 && !Output.Text.Contains("AFTER-123"); i++) await Task.Delay(600);
            Ensure(Output.Text.Contains("AFTER-123"));
            if (SmokeCapture)
                await CaptureAsync("windows-shell", ElementTheme.Dark);
        }
        finally
        {
            await ConsoleOperationAsync("close");
        }

        Ensure(shell == null && !uncertain);
    }

    private async Task CaptureAsync(string name, ElementTheme theme, FrameworkElement? targetElement = null)
    {
        Frame.RequestedTheme = theme;
        await RenderProofAsync(name, targetElement ?? Frame);
    }

    internal static async Task RenderProofAsync(string name, FrameworkElement element, bool popup = false)
    {
        await Task.Delay(popup ? 200 : 700);
        var target = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        try
        {
            await target.RenderAsync(element);
        }
        catch (ArgumentException) when (popup && element.IsLoaded)
        {
            // A flyout can still be attaching to its separate composition surface.
            await Task.Delay(250);
            element.UpdateLayout();
            Ensure(element.IsLoaded && element.ActualWidth > 0 && element.ActualHeight > 0);
            target = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await target.RenderAsync(element);
        }

        Ensure(target.PixelWidth > 0 && target.PixelHeight > 0);
        using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
            Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
        var pixels = await target.GetPixelsAsync();
        using var reader = Windows.Storage.Streams.DataReader.FromBuffer(pixels);
        var bytes = new byte[pixels.Length];
        reader.ReadBytes(bytes);
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
            (uint)target.PixelWidth, (uint)target.PixelHeight, 96, 96, bytes);
        await encoder.FlushAsync();
        stream.Seek(0);
        using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        await stream.AsStreamForRead().CopyToAsync(file);
    }

    private static void Ensure(bool ok)
    {
        if (!ok) throw new InvalidOperationException();
    }
}
#endif
