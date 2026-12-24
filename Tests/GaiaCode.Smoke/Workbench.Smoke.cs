#if GAIA_SMOKE
using Microsoft.UI.Xaml;
using Gaia.Sdk.Code;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    internal async Task VerifyCheckStatesAsync()
    {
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
        ShowResult("Checks passed", new CodeCheck("Layout", "passed", "12 passed"));
        ShowResult("Checks incomplete", new CodeCheck("Layout", "unknown", null));
        ShowResult("Checks failed", new CodeCheck("Unit", "passed", "12 passed"), new CodeCheck("Layout", "failed", "Phone layout overflows by 32px"));
        await Task.Delay(400);
        OpenCheckOutput(ViewOutput, new RoutedEventArgs());
        await CaptureAsync("checks-failed", ElementTheme.Dark);
        Ensure(Checks.Visibility == Visibility.Visible && Results.Text.StartsWith("Layout · failed"));
        ShowResult("No test results");
        await CaptureAsync("checks-missing", ElementTheme.Light);
        Ensure(RunFromChecks.Content as string == "Run checks" && ViewOutput.Visibility == Visibility.Collapsed && Results.Text == "");
        Ensure(connection == null);
    }

    internal async Task<string> VerifyLiveAsync()
    {
        var code = Environment.GetEnvironmentVariable("GAIA_SMOKE_PAIR")!;
        Environment.SetEnvironmentVariable("GAIA_SMOKE_PAIR", null);
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
        var id = Environment.GetEnvironmentVariable("GAIA_SMOKE_SESSION")!;
        if (!endpoint.IsLoopback) throw new InvalidDataException();

        var proof = "pair, list, review";
        try
        {
            await ConnectAsync(endpoint, code);
            timer.Stop();
            Ensure(Workspace.Visibility == Visibility.Visible && sessions.Any(item => item.Id == id));
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LINKED_READ") == "1")
            {
                await VerifyLinkedReadAsync(id);
                proof += ", live linked pair and independent review reads";
            }
            if (access is { CanCreate: true, ModelChoices.Length: > 1 } grant)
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
                ModelPicker.SelectedItem = grant.ModelChoices.First(item => item != grant.Model);
                Ensure(ModelName.Text == (string?)ModelPicker.SelectedItem);
                if (Environment.GetEnvironmentVariable("GAIA_SMOKE_CAPTURE") == "1")
                {
                    AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1220, 780));
                    AppWindow.Show(false);
                    await CaptureAsync("windows-create", ElementTheme.Dark);
                }
                proof += ", model choices";
            }
            await OpenAsync(id);
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_REPAIR") is { Length: > 0 } name)
            {
                Environment.SetEnvironmentVariable("GAIA_SMOKE_REPAIR", null);
                var interrupted = Environment.GetEnvironmentVariable("GAIA_SMOKE_REPAIR_INTERRUPTED") == "1";
                Prompt.Text = "Private unsent re-pair draft";
                if (interrupted)
                {
                    await ReadFileAsync("docs/testing.md");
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
                    return proof + ", denied re-pair cleared suspended drafts and private workspace";
                }
                if (interrupted)
                {
                    Ensure(connection == null && resume?.File?.Path == "docs/testing.md" && !Endpoint.IsEnabled &&
                        Forget.Visibility == Visibility.Visible && Workspace.Visibility == Visibility.Collapsed &&
                        Prompt.Text.Length == 0 && Source.Text.Length == 0);
                    await input.WriteAsync(new byte[] { 1 }, timeout.Token);
                    var retry = await reader.ReadLineAsync(timeout.Token) ?? throw new InvalidDataException();
                    await GuardedAsync(() => ConnectAsync(endpoint, retry));
                    Ensure(dirty && opened?.Path == "docs/testing.md" && Source.Text.EndsWith("Private unsaved editor draft"));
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
            }
            if (access?.CanChooseModel(detail) == true)
            {
                Ensure(ModelPicker.Visibility == Visibility.Visible && (string?)ModelPicker.SelectedItem == detail!.Model);
                var alternative = access.ModelChoices.First(value => value != detail!.Model);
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
            if (access!.Targets?.FirstOrDefault(item => item.Id == detail!.TargetId) is { Local: true } localTarget)
            {
                var snapshot = await connection!.RepositoryStatusAsync(localTarget.Id);
                Ensure(DescribeBranch(localTarget, snapshot, access.Model).Contains(snapshot.Base));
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
                    await ReadStatusAsync(connection!, detail!);
                    Ensure(!stale && !WorkspaceWarning.IsOpen && !retryRead.Pending);
                    proof += ", synthetic changed/offline and live recheck";
                }
                var location = await connection!.WorktreeLocationAsync(id);
                Ensure(!string.IsNullOrWhiteSpace(location.Directory));
                proof += ", local session, base, location and allowed controls";
                if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LOCAL_SCOPES") == "1")
                {
                    SetBusy(true);
                    try
                    {
                        foreach (var scope in ViewModels.ReviewModel.Scopes)
                        {
                            Scope.SelectedItem = scope;
                            await ReadScopeAsync(scope.Key);
                            Ensure(review.Scope == scope.Key);
                            if (scope.Key is "committed" or "staged")
                                Ensure(review.Files.Length == 0);
                            else
                            {
                                Ensure(review.Files.Length == 2);
                                Ensure(review.Files.Single(file => file.Path == "docs/local-guide.md").Gutters == CodeGutters.After);
                                Ensure(review.Files.Single(file => file.Path == "docs/testing.md").Gutters == CodeGutters.Both);
                            }
                        }
                        proof += ", all six local review scopes";
                    }
                    finally
                    {
                        ResetReview(detail);
                        SetBusy(false);
                    }
                }
            }
            Ensure(detail?.Review != null && review.Revision == detail.Review.Revision);
            Ensure(Results.Text.Length > 0 || ViewModel.Conversation.Checks.Outcome == GaiaCode.ViewModels.CheckOutcome.Missing);
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_ARCHIVE") == "1")
            {
                Ensure(access is { Projects: true, Archive: true } && !navigator.IsArchived(detail!));
                Ensure(Archive.Visibility == Visibility.Visible);
                await ArchiveCurrentAsync();
                try
                {
                    Ensure(Archived.IsChecked == true && (string)Archive.Content == "Restore");
                    Ensure(navigator.IsArchived(detail!) && Sessions.SelectedItem != null);
                    Ensure(!navigator.Filter(sessions, "", null).Any(item => item.Session.Id == id));
                }
                finally
                {
                    if (navigator.IsArchived(detail!)) await ArchiveCurrentAsync();
                }
                Ensure(!navigator.IsArchived(detail!) && Archived.IsChecked == false && Sessions.SelectedItem != null);
                proof += ", archive and restore";
            }
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_V3") == "1")
            {
                await VerifyReviewAsync(id);
                proof += ", projects, pins, six scopes (including legacy fallback), fold, stage and unstage, read side discussion";
                if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SIDE") == "1") proof += ", side question answered";
            }
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_CAPTURE") == "1")
            {
                AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1550, 880));
                AppWindow.Show(false);
                await CaptureAsync("windows-review", ElementTheme.Dark);
                if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GUTTERS") == "1")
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
                        @@ -12,2 +12,2 @@
                         Context
                        -Old line
                        +New line
                        """, false, [], [new("added.txt", "A"), new("removed.txt", "D"), new("shared.txt", "M")]), "branch");
                    Ensure(review.Files[0].Gutters == CodeGutters.After && review.Files[1].Gutters == CodeGutters.Before &&
                           review.Files[2].Gutters == CodeGutters.Both);
                    expanded = true;
                    LayoutPanes();
                    await CaptureAsync("windows-gutters-test", ElementTheme.Dark);
                    expanded = false;
                    LayoutPanes();
                    ResetReview(detail);
                    proof += ", added/deleted/mixed gutter fixture";
                }
                if (Environment.GetEnvironmentVariable("GAIA_SMOKE_GRANT_FORM") == "1")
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
                        proof += ", native grant/revoke forms";
                    }
                    finally
                    {
                        prompt.Hide();
                        await pending;
                    }
                }
                AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 510, 720));
                await CaptureAsync("windows-review-narrow", ElementTheme.Light);
            }

            View.SelectedItem = View.Items[1];
            Ensure(Checks.Visibility == Visibility.Visible);
            await LoadFilesAsync();
            var files = Paths.ItemsSource as string[] ?? [];
            Ensure(files.Length > 0);
            var path = files.FirstOrDefault(file => file == "docs/testing.md") ?? files[0];
            await ReadFileAsync(path);
            Ensure(opened?.Path == path && !dirty);
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_CAPTURE") == "1")
            {
                SetBusy(true);
                View.SelectedItem = View.Items[2];
                Paths.SelectedItem = path;
                SetBusy(false);
                DisplayPanel();
                AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1550, 880));
                await Task.Delay(250);
                expanded = true;
                LayoutPanes();
                FilePanel.IsPaneOpen = true;
                foreach (var node in FileTree.RootNodes)
                    if (node.Content is ViewModels.FolderItem { Text: "docs" }) node.IsExpanded = true;
                await CaptureAsync("windows-editor", ElementTheme.Dark);
                await LineNumbers.TestScrollAsync();
            }
            proof += ", files and native editor";
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SHELL") == "1")
            {
                await VerifyShellAsync();
                proof += ", interactive shell, state, interrupt, reconnect, explicit close";
            }

            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_WRITE") == "1")
            {
                Ensure(path == "docs/testing.md");
                var original = opened!.Content;
                try
                {
                    Source.Text = original + "\n<!-- GAIA Windows acceptance -->\n";
                    MeasureEdit();
                    Ensure(dirty);
                    await SaveFileAsync();
                    Ensure(!dirty && opened!.Content.Contains("<!-- GAIA Windows acceptance -->", StringComparison.Ordinal));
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

                Ensure(opened!.Content == original);
                proof += ", guarded file save and restore";
            }

            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_COMMAND") == "1")
            {
                View.SelectedItem = View.Items[3];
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
        }
        finally
        {
            await DisconnectAsync();
        }

        Ensure(connection == null && Workspace.Visibility == Visibility.Collapsed && sessions.Length == 0);
        return proof + ", disconnect";
    }

    private async Task VerifyReviewAsync(string id)
    {
        Ensure(access is { ReviewScopes: true, SideChat: true, Projects: true } && CanStage);
        var api = connection!;
        var store = await api.ProjectsAsync();
        var previous = store.Items.SingleOrDefault(item => item.SessionId == id);
        var unique = "Windows QA " + Guid.NewGuid().ToString("N")[..8];
        store = await api.CreateProjectAsync(store.Version, unique);
        var project = store.Projects.Single(item => item.Name == unique).Id;
        try
        {
            store = await api.RenameProjectAsync(store.Version, project, unique + " review");
            store = await api.PinProjectAsync(store.Version, project, true);
            store = await api.AssignSessionAsync(store.Version, id, project);
            store = await api.PinSessionAsync(store.Version, id, true);
            navigator.Load(store);
            RefreshProjects();
            Project.SelectedItem = Project.Items.OfType<ViewModels.ProjectChoice>().Single(item => item.Id == project);
            Ensure(CurrentProject is { Pinned: true } && CurrentProject.Title == unique + " review");
            Ensure(Sessions.Items.Count == 1 && Sessions.SelectedItem is ViewModels.SessionRow { Pinned: true });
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

        SetBusy(true);
        try
        {
            foreach (var scope in ViewModels.ReviewModel.Scopes)
            {
                Scope.SelectedItem = scope;
                await ReadScopeAsync(scope.Key);
                Ensure(review.Scope == scope.Key && (review.Revision != null || scope.Key == "last"));
            }
            await ReadScopeAsync("unstaged");
            var path = review.Files.Single(file => file.Path == "docs/testing.md").Path;
            Ensure(Patch.RowCount > review.Files.Length && (await api.DiffAsync(id, "staged")).Files?.Length == 0);
            Patch.FoldAll(true);
            Ensure(Patch.RowCount == review.Files.Length);
            Patch.FoldAll(false);
            var staged = await api.Sessions.ActAsync(Guid.NewGuid(), detail!, "stage", path: path);
            try
            {
                Accept(staged);
                await ReadScopeAsync("staged");
                Ensure(review.Files.Any(file => file.Path == path));
            }
            finally
            {
                Accept(await api.Sessions.ActAsync(Guid.NewGuid(), staged, "unstage", path: path));
            }

            Ensure((await api.DiffAsync(id, "staged")).Files?.Length == 0);
            await LoadSideAsync();
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_SIDE") == "1")
            {
                var version = detail!.Version;
                var question = "Which file changed in this revision? Please return only its repository path.";
                var response = await api.AskAsync(id, Guid.NewGuid(), question);
                RenderQuestions(response);
                Ensure(response.Messages.Last().Answer.Contains("docs/testing.md", StringComparison.Ordinal));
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

    private async Task VerifyShellAsync()
    {
        Ensure(SupportsShell);
        View.SelectedItem = View.Items[3];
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
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_CAPTURE") == "1")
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

    internal static async Task RenderProofAsync(string name, FrameworkElement element)
    {
        await Task.Delay(700);
        var target = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await target.RenderAsync(element);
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
