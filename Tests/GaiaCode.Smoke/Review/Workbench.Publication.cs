#if GAIA_SMOKE
using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public CodeSession? Publication { get; init; }
        public List<string> Publications { get; } = [];
        public List<string?> FollowUpHeads { get; } = [];

        private object PublicationReply(string route, JsonElement payload)
        {
            var reviewed = Publication!;
            Ensure(payload.GetProperty("requestId").GetGuid() != Guid.Empty);
            if (route == $"/api/v1/code/sessions/{reviewed.Id}/turns")
            {
                Ensure(payload.GetProperty("prompt").GetString() == "Explain the patch.");
                Ensure(!payload.TryGetProperty("action", out _));
                FollowUpHeads.Add(payload.TryGetProperty("githubHead", out var head) ? head.GetString() : null);
                return reviewed with { Version = payload.GetProperty("version").GetInt64() + 1 };
            }

            Ensure(!payload.TryGetProperty("githubHead", out _));
            if (route == $"/api/v1/code/sessions/{reviewed.Id}/side")
                return new CodeDiscussion([]);

            if (route == "/api/v1/code/sessions")
            {
                Ensure(payload.GetProperty("branchName").GetString() == reviewed.Branch);
                if (payload.GetProperty("targetId").GetString() == "studio")
                {
                    Ensure(payload.GetProperty("accessMode").GetString() == "full" &&
                        payload.GetProperty("baseBranch").GetString() == "release/next" &&
                        payload.GetProperty("expectedBase").GetString() == new string('a', 40));
                    Publications.Add("studio");
                    return reviewed;
                }
                var local = payload.GetProperty("targetId").GetString() == "local";
                Ensure(payload.TryGetProperty("expectedBase", out var expected) == local);
                if (local) Ensure(expected.GetString() == new string('b', 40));
                Publications.Add(local ? "local" : "managed");
                return reviewed;
            }

            Ensure(route == $"/api/v1/code/sessions/{reviewed.Id}/actions");
            Ensure(payload.GetProperty("revision").GetString() == reviewed.Review!.Revision);
            Ensure(payload.GetProperty("version").GetInt64() == Publications.Count);
            var action = payload.GetProperty("action").GetString()!;
            if (action == "draft") Ensure(payload.GetProperty("body").GetString() == "Calendar layout");
            Publications.Add(action);
            var updated = reviewed with { Version = Publications.Count, Pushed = reviewed.CommitSha };
            return action switch
            {
                "push" => updated with { GithubActions = ["draft"] },
                "draft" or "ready" => updated with
                {
                    PullRequest = "https://github.com/sample/calendar/pull/2",
                    PullRequestReady = action == "ready",
                    GithubActions = action == "draft" ? ["ready"] : ["merge"]
                },
                _ => throw new InvalidOperationException("A merge must never be sent by the publication smoke test.")
            };
        }
    }

    internal async Task VerifyPublicationAsync()
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1120, 850));
        AppWindow.Show(false);
        Entry.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
        for (var i = 0; i < 50 && !Frame.IsLoaded; i++)
            await Task.Delay(100);
        Ensure(Frame.XamlRoot != null && Frame.IsLoaded);
        VerifyGrantDestination();
        VerifyReplyLinks();
        var target = new CodeTarget("repo", "Calendar", "main", "Managed Docker");
        access = new(true, 1, true, true, [target], ["push", "draft", "ready", "merge", "comment", "rerun"], Ci: true);
        Target.ItemsSource = access.Targets;
        Target.SelectedIndex = 0;
        Render();
        Ensure(BranchOptions.Visibility == Visibility.Collapsed);
        access = access with { CustomBranches = true };
        Render();
        Ensure(BranchOptions.Visibility == Visibility.Visible && !BranchFlyout.IsOpen);
        Ensure(TryTaskBranch(target, out var automatic) && automatic == null);
        Ensure(BranchCaption.Text.Contains("Automatic"));
        if (SmokeCapture) await CaptureAsync("branch-automatic", ElementTheme.Dark);
        await Task.Delay(200);
        BranchFlyout.ShowAt(BranchOptions);
        await Task.Delay(350);
        Ensure(TaskBranch.IsLoaded && BranchBase.Text.Contains(target.Branch));
        TaskBranch.Text = "main";
        await AwaitVoiceAsync(() => !BranchDone.IsEnabled && BranchIssue.Visibility == Visibility.Visible,
            "Reject a task branch that matches the starting branch");
        Ensure(!TryTaskBranch(target, out _));
        TaskBranch.Text = "feature/calendar";
        await AwaitVoiceAsync(() => BranchDone.IsEnabled && BranchCaption.Text.Contains(TaskBranch.Text),
            "Show the valid task branch");
        Ensure(TryTaskBranch(target, out var named) && named == TaskBranch.Text);
        if (SmokeCapture) await SettingsProofAsync("branch-settings", BranchSheet);
        InvokeButton(AutomaticBranch);
        await Task.Delay(350);
        Ensure(!BranchFlyout.IsOpen && TaskBranch.Text.Length == 0);
        BranchFlyout.ShowAt(BranchOptions);
        await Task.Delay(250);
        TaskBranch.Text = named!;
        await Task.Delay(150);
        InvokeButton(BranchDone);
        await Task.Delay(300);
        Ensure(!BranchFlyout.IsOpen && BranchCaption.Text.Contains(named!));
        Feedback.IsOpen = false;
        if (SmokeCapture) await CaptureAsync("task-branch", ElementTheme.Dark);
        await VerifyCheckoutOptionsAsync(target);
        ResetWorkspace();
        Ensure(TaskBranch.Text.Length == 0 && connection == null);

        var task = new CodeSession("id", "Fix midnight events", target.Name, named!, target.Host, "gpt-5.4", "review", 1,
            DateTimeOffset.UtcNow, TargetId: target.Id, Github: true, Destination: "github.com/sample/calendar",
            Review: new("saved", "", false, [new("Layout", "passed", "12 passed")]),
            CommitSha: new string('a', 40), CommitRevision: "saved",
            History: [new("Keep overnight events on their local start date.", "The calendar now uses the local start date. All 12 tests passed.")]);
        Accept(task);
        Ensure(Push.Visibility == Visibility.Collapsed);
        using var fixture = new ToolsFixture { Publication = task with { Version = 2, GithubActions = ["push"] } };
        using var peer = await CodeConnection.PairAsync(fixture.Start(), FixtureToken);
        var options = new CodeAgentOptions(null) { BranchName = named };
        await peer.CreateLocalTurnAsync(Guid.NewGuid(), "local", "Work", new string('b', 40), new(), options);
        var reviewed = await peer.Sessions.CreateTurnAsync(Guid.NewGuid(), target.Id, "Work", new(), options);
        connection = peer;
        Accept(reviewed);
        await VerifyPublicationDialogAsync("push");
        await VerifyPublicationDialogAsync("draft");
        Ensure(!RevisionFlyout.IsOpen && PublicationStatus.Text == "PR #2  ·  Draft · aaaaaaaa");
        await Task.Delay(350);
        if (SmokeCapture) await CaptureAsync("pr-review", ElementTheme.Dark);
        await VerifyPublicationDialogAsync("ready");
        Ensure(!RevisionFlyout.IsOpen && PublicationStatus.Text.StartsWith("PR #2  ·  Ready for review"));
        await VerifyPublicationDialogAsync("merge");
        Ensure(fixture.Publications.SequenceEqual(["local", "managed", "push", "draft", "ready"]));
        var ready = detail!;
        await peer.AskAsync(ready.Id, Guid.NewGuid(), "Explain the patch.");
        await new LinkedTasksClient(peer.Sessions).SendAsync(new(ready, Guid.NewGuid(), "Explain the patch."), default);
        Prompt.Text = "Explain the patch.";
        for (var tick = 0; tick < 40 && !Send.IsEnabled; tick++)
            await Task.Delay(50);
        InvokeButton(Send);
        for (var tick = 0; tick < 100 && (busy || Prompt.Text.Length > 0); tick++)
            await Task.Delay(50);
        Ensure(!busy && Prompt.Text.Length == 0 && fixture.FollowUpHeads.SequenceEqual([null, ready.Pushed]));
        Accept(ready with { Version = 7, PullRequest = null, PullRequestReady = null, GithubActions = [] });
        Prompt.Text = "Explain the patch.";
        await AwaitVoiceAsync(() => Send.IsEnabled, "Send a follow-up before opening a pull request");
        InvokeButton(Send);
        await AwaitVoiceAsync(() => !busy && Prompt.Text.Length == 0, "Complete pushed-branch follow-up");
        Ensure(fixture.FollowUpHeads.SequenceEqual([null, ready.Pushed, ready.Pushed]));
        connection = null;
        Accept(ready with { Version = 9, MergedSha = new string('b', 40) });
        Ensure(Push.Visibility == Visibility.Collapsed && PublicationStatus.Text.StartsWith("PR #2  ·  Merged"));
        Accept(ready with { Version = 10, PullRequest = "https://github.com/sample/calendar/pull/3" });
        Ensure(!RevisionFlyout.IsOpen && PublicationStatus.Text.StartsWith("PR #3  ·  Ready for review"));
        connection = peer;
        await VerifyRelatedNavigationAsync(detail!);
        connection = null;
    }

    private async Task VerifyCheckoutOptionsAsync(CodeTarget previous)
    {
        var managed = previous with
        {
            Id = "primary", AccessModes = ["workspace", "read"], BaseBranches = ["main", "develop"],
            RelatedTargetIds = ["widgets", "api"]
        };
        var desktop = previous with
        {
            Id = "studio", Local = true, Host = "Local Agent · Studio PC", AccessModes = ["read", "workspace", "full"]
        };
        pairedEndpoint = "https://studio.example/api/v1";
        access = access! with
        {
            Targets = [managed, desktop, managed with { Id = "widgets", Name = "Widgets" },
                managed with { Id = "api", Name = "Calendar API" }]
        };
        Target.ItemsSource = access.Targets;
        Target.SelectedIndex = 0;
        Render();
        Ensure(Checkout.Value.AccessMode == "workspace" && FullMode.Visibility == Visibility.Collapsed);
        BranchFlyout.ShowAt(BranchOptions);
        await Task.Delay(350);
        Ensure(StartingBranch.Items.Count == 2 && RepositoryChoices.Items.Count == 2);
        await PickBranchAsync("develop");
        MoreRepositories.IsExpanded = true;
        AllEligible.IsChecked = false;
        ChangeRepositoryScope();
        Ensure(Checkout.Value.AdditionalTargetIds is { Count: 0 });
        RepositoryChoices.SelectedItems.Add(RepositoryChoices.Items[0]);
        await Task.Delay(500);
        Ensure(Checkout.Value is { BaseBranch: "develop", AdditionalTargetIds: ["widgets"] });
        if (SmokeCapture) await SettingsProofAsync("workspace-options", BranchSheet);
        BranchFlyout.Hide();
        await Task.Delay(250);
        Target.SelectedIndex = 1;
        Render();
        Ensure(Checkout.Value is { BaseBranch: null, AdditionalTargetIds: null, AccessMode: "workspace" });
        PermissionFlyout.ShowAt(Permissions);
        await Task.Delay(350);
        Ensure(FullMode.Visibility == Visibility.Visible && GitHubSettings.NavigateUri.AbsoluteUri == "https://studio.example/integrations/github");
        ReadMode.IsChecked = true;
        Ensure(Checkout.Value.AccessMode == "read" && RequestedPermissions() == null);
        WorkspaceMode.IsChecked = true;
        if (SmokeCapture) await SettingsProofAsync("access-levels", PermissionSheet);
        FullMode.IsChecked = true;
        Ensure(Checkout.Value.AccessMode == "full" && ModeExplanation.Text.Contains("credentials") && connection == null);
        if (SmokeCapture) await SettingsProofAsync("full-warning", PermissionSheet);
        PermissionFlyout.Hide();
        await Task.Delay(250);
        WorkspaceMode.IsChecked = true;
        await VerifyBranchCatalogAsync(desktop);
        pairedEndpoint = "";
    }

    private async Task VerifyBranchCatalogAsync(CodeTarget desktop)
    {
        using var fixture = new ToolsFixture
        {
            Publication = new CodeSession("preview", "Inspect calendar", desktop.Name, "feature/calendar", desktop.Host,
                "gpt-5.4", "review", 1, DateTimeOffset.UtcNow, TargetId: desktop.Id) { AccessMode = "full" }
        };
        using var peer = await CodeConnection.PairAsync(fixture.Start(), FixtureToken);
        connection = peer;
        try
        {
            MoreRepositories.IsExpanded = false;
            BranchFlyout.ShowAt(BranchOptions);
            await AwaitVoiceAsync(() => StartingBranch.Items.Count == 256, "Read local starting branches");
            Ensure(BranchSelector.IsEnabled && !BranchChoices.IsOpen && BranchBase.Text == desktop.Branch);
            if (SmokeCapture) await SettingsProofAsync("workspace-dark", BranchSheet);
            BranchChoices.ShowAt(BranchSelector);
            await Task.Delay(400);
            Ensure(BranchChoices.IsOpen && BranchFlyout.IsOpen && BranchSearch.IsLoaded);
            Ensure(StartingBranch.ActualHeight <= 200 && StartingBranch.ActualHeight > 0 && BranchSearch.FocusState != FocusState.Unfocused);
            if (SmokeCapture) await SettingsProofAsync("branches-dark", BranchList);
            BranchSearch.Text = "unlisted";
            await AwaitVoiceAsync(() => StartingBranch.Items.Count == 0, "Present no matches");
            Ensure(Checkout.Value.BaseBranch == null && BranchMatches.Text == "No matching branches");
            if (SmokeCapture) await SettingsProofAsync("branches-empty", BranchList);
            BranchSearch.Text = "RELEASE";
            await AwaitVoiceAsync(() => StartingBranch.Items.Count == 2, "Find release branches");
            if (SmokeCapture) await SettingsProofAsync("branch-picker", BranchList);
            await InvokeBranchAsync("release/next");
            await Task.Delay(300);
            Ensure(Checkout.Value.BaseBranch == "release/next" && Checkout.Issue(desktop, access) == null);
            Ensure(TaskBranch.Text == "feature/calendar" && BranchBase.Text == "release/next" &&
                !BranchChoices.IsOpen && BranchFlyout.IsOpen);
            var preview = await peer.RepositoryStatusForBranchAsync(desktop.Id, Checkout.Value.BaseBranch);
            Ensure(preview.Base == new string('a', 40));
            BranchFlyout.Hide();
            await Task.Delay(300);
            Frame.RequestedTheme = ElementTheme.Light;
            BranchFlyout.ShowAt(BranchOptions);
            await Task.Delay(400);
            Ensure(BranchBase.Text == "release/next" && BranchSearch.Text == "");
            if (SmokeCapture) await SettingsProofAsync("workspace-light", BranchSheet);
            BranchChoices.ShowAt(BranchSelector);
            await Task.Delay(300);
            BranchSearch.Text = "calendar-249";
            await AwaitVoiceAsync(() => StartingBranch.Items.Count == 1, "Find indexed branch");
            if (SmokeCapture) await SettingsProofAsync("branches-light", BranchList);
            BranchChoices.Hide();
            await Task.Delay(250);
            Ensure(Checkout.Value.BaseBranch == "release/next" && BranchFlyout.IsOpen);
            BranchFlyout.Hide();
            await Task.Delay(300);
            Target.SelectedIndex = 0;
            Render();
            BranchFlyout.ShowAt(BranchOptions);
            await Task.Delay(500);
            Ensure(StartingBranch.Items.Count == 2 && StartingBranch.SelectedItem as string == "main");
            Ensure(BranchSearch.Visibility == Visibility.Collapsed && Checkout.Value.BaseBranch == null);
            BranchFlyout.Hide();
            await Task.Delay(250);
            Target.SelectedIndex = 1;
            Render();
            BranchFlyout.ShowAt(BranchOptions);
            await AwaitVoiceAsync(() => StartingBranch.Items.Count == 256, "Reload after target change");
            await PickBranchAsync("release/next");
            BranchFlyout.Hide();
            await Task.Delay(300);
            PermissionFlyout.ShowAt(Permissions);
            await Task.Delay(300);
            if (SmokeCapture) await SettingsProofAsync("permissions-light", PermissionSheet);
            PermissionFlyout.Hide();
            await Task.Delay(300);
            await VerifyAccessConfirmationAsync(peer, desktop, fixture);
        }
        finally { connection = null; Frame.RequestedTheme = ElementTheme.Dark; }
    }

    private static Task SettingsProofAsync(string name, FrameworkElement item)
    {
        DependencyObject? ancestor = item;
        while (ancestor != null && ancestor is not FlyoutPresenter) ancestor = VisualTreeHelper.GetParent(ancestor);
        var presenter = (FlyoutPresenter)ancestor!;
        Ensure(presenter.CornerRadius.TopLeft > 0 && presenter.CornerRadius.BottomRight > 0);
        Ensure(item is StackPanel panel && panel.CornerRadius == presenter.CornerRadius);
        return RenderProofAsync(name, item, true);
    }

    private async Task PickBranchAsync(string name)
    {
        BranchChoices.ShowAt(BranchSelector);
        await Task.Delay(350);
        Ensure(BranchFlyout.IsOpen && BranchChoices.IsOpen && StartingBranch.Items.Contains(name));
        await InvokeBranchAsync(name);
        await Task.Delay(250);
        Ensure(BranchFlyout.IsOpen && !BranchChoices.IsOpen && BranchBase.Text == name);
    }

    private async Task InvokeBranchAsync(string name)
    {
        StartingBranch.ScrollIntoView(name);
        await AwaitVoiceAsync(() => StartingBranch.ContainerFromItem(name) is ListViewItem { IsLoaded: true },
            "Find branch in virtualized results");
        var row = (ListViewItem)StartingBranch.ContainerFromItem(name);
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(row);
        if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
            invoke.Invoke();
        else SelectStartingBranch(name);
    }

    private async Task VerifyAccessConfirmationAsync(CodeConnection peer, CodeTarget desktop, ToolsFixture fixture)
    {
        Task Start() => PrepareTurnAsync(peer, desktop, new(null, null, desktop.Id, null, default, null,
            "Inspect calendar", false, null, "", null, null, "feature/calendar", null, Checkout.Value), [], null);
        foreach (var mode in new[] { ReadMode, WorkspaceMode, FullMode })
        {
            mode.IsChecked = true;
            var run = Start();
            var dialog = await WaitForWorkflowDialogAsync(run);
            Ensure(dialog.DefaultButton == ContentDialogButton.Close && dialog.CornerRadius.TopLeft > 0);
            Ensure(dialog.IsPrimaryButtonEnabled == (mode != FullMode));
            if (mode == FullMode && SmokeCapture) await RenderProofAsync("full-confirmation-light", dialog, true);
            dialog.Hide();
            await run.WaitAsync(TimeSpan.FromSeconds(6));
            Ensure(fixture.Publications.Count == 0 && Checkout.Value.BaseBranch == "release/next");
        }
        Ensure(Checkout.Value.AccessMode == "workspace" && WorkspaceMode.IsChecked == true);
        Frame.RequestedTheme = ElementTheme.Dark;
        FullMode.IsChecked = true;
        var start = Start();
        var confirmation = await WaitForWorkflowDialogAsync(start);
        var content = (StackPanel)((ScrollViewer)confirmation.Content).Content;
        var input = content.Children.OfType<TextBox>().Single();
        input.Text = "full";
        Ensure(!confirmation.IsPrimaryButtonEnabled);
        input.Text = "FULL";
        await Task.Delay(150);
        Ensure(confirmation.IsPrimaryButtonEnabled && fixture.Publications.Count == 0);
        if (SmokeCapture) await RenderProofAsync("full-confirmation-dark", confirmation, true);
        InvokeButton(LinkedButtons(confirmation).Single(button => button.Name == WorkflowPrimary));
        await start.WaitAsync(TimeSpan.FromSeconds(8));
        Ensure(fixture.Publications.SequenceEqual(["studio"]) && detail?.AccessMode == "full");
    }

    private async Task VerifyWorktreeAsync(CodeSession session)
    {
        var previous = access!;
        var local = new CodeTarget(session.TargetId!, session.Repository, "main", "Local Agent · Studio PC")
            { Local = true, Interactive = true };
        access = previous with { Targets = [local], Interactive = true, WorktreeStatus = true };
        Accept(session with { Host = local.Host });
        await VerifyLocalAsync();
        Ensure(WorkspaceWarning.IsOpen && CheckSuccess.Visibility == Visibility.Collapsed);
        Ensure(CheckHeading.Text.StartsWith("Last review") && !Commit.IsEnabled && !Push.IsEnabled);
        if (SmokeCapture) await CaptureAsync("stale-worktree", ElementTheme.Light);
        SetWorkspaceStatus(true);
        Ensure(!WorkspaceWarning.IsOpen && CheckSuccess.Visibility == Visibility.Visible);
        var pending = VerifyLocalAsync();
        Accept(session with { Host = local.Host, Version = session.Version + 1 });
        await pending;
        Ensure(!WorkspaceWarning.IsOpen && CheckWorkspace.Content as string == "Verify worktree");
        access = previous;
    }

    private async Task VerifyRelatedNavigationAsync(CodeSession parent)
    {
        Ensure(RelatedGroup.Visibility == Visibility.Collapsed);
        var child = new CodeRelatedTask("child", "api", "Calendar API", "Managed Docker", "feature/calendar", 2, "review", false,
            ChangedFiles: 2, Checks: ["passed"],
            PullRequest: "https://github.com/example/calendar-api/pull/7");
        var many = Enumerable.Range(1, 12).Select(i => child with
        {
            Id = $"child-{i}", Repository = $"Calendar service {i}", TargetId = $"calendar-{i}",
            Host = i % 2 == 0 ? "Managed Docker" : "Local Agent · Studio PC",
            PullRequest = $"https://github.com/example/calendar-{i}/pull/{i + 10}"
        }).ToArray();
        const string patch = "diff --git a/src/week.ts b/src/week.ts\n--- a/src/week.ts\n+++ b/src/week.ts\n" +
            "@@ -1,3 +1,3 @@\n export function day(date: Date) {\n-  return date.getUTCDay()\n+  return date.getDay()\n }\n";
        Accept(parent with { Version = parent.Version + 1,
            History = [new("Keep overnight events on their local start date.",
                "Overnight events now stay on their **local start date**.\n\n" +
                "An event from 11:30 PM to 1:00 AM stays on the first day.\n\n" +
                "All **12 tests passed** across six time zones.")],
            Review = parent.Review! with { Diff = patch, Files = [new("src/week.ts", "M")] } });
        ClosePane(this, new RoutedEventArgs());
        Ensure(CheckCard.Visibility == Visibility.Visible && ShowReview.Visibility == Visibility.Visible);
        Ensure(RepositoryListButton.Visibility == Visibility.Collapsed);
        if (SmokeCapture) await CaptureAsync("single-result", ElementTheme.Dark);
        await VerifyWorktreeAsync(detail!);
        Accept(parent with { Version = detail!.Version + 1, RelatedTasks = many, Review = detail.Review });
        InvokeButton(RepositoryListButton);
        await Task.Delay(400);
        Ensure(RelatedSearch.Visibility == Visibility.Visible && RelatedRows.Items.Count == 13);
        RelatedSearch.Text = "Studio PC";
        await AwaitVoiceAsync(() => RelatedRows.Items.Count == 6, "Filter repositories by host");
        if (SmokeCapture) await CaptureAsync("repositories-filtered", ElementTheme.Dark);
        RelatedSearch.Text = "unlisted";
        await AwaitVoiceAsync(() => NoRelatedMatch.Visibility == Visibility.Visible, "Show empty search");
        RelatedGroup.IsExpanded = false;
        parent = detail!;
        Accept(parent with { Version = parent.Version + 1,
            History = [new("Update the calendar across all three repositories. Open draft pull requests.",
                "Overnight events stay on their local start date. All workspace checks passed.\n\n" +
                "- [sample/calendar #3](https://github.com/sample/calendar/pull/3)\n" +
                "- [example/calendar-api #7](https://github.com/example/calendar-api/pull/7)\n" +
                "- [example/widgets #18](https://github.com/example/widgets/pull/18)")],
            RelatedTasks = [child, child with
        {
            Id = "other", TargetId = "other", Repository = "Widgets", Host = "Local Agent · Studio PC",
            PullRequest = "https://github.com/example/widgets/pull/18", PullRequestReady = true
        }] });
        Ensure(RelatedGroup.Visibility == Visibility.Visible && !RelatedGroup.IsExpanded);
        ClosePane(this, new RoutedEventArgs());
        Ensure(ShowReview.Visibility == Visibility.Collapsed && CheckCard.Visibility == Visibility.Collapsed);
        Ensure(RepositoryListButton.Visibility == Visibility.Visible);
        if (SmokeCapture) await CaptureAsync("multi-result", ElementTheme.Dark);
        InvokeButton(RepositoryListButton);
        await Task.Delay(450);
        Ensure(RelatedRows.Items.Count == 3);
        if (SmokeCapture) await CaptureAsync("related-repositories", ElementTheme.Dark);
        var check = Descendants<Button>(RelatedRows).Single(item => item.Content is TextBlock { Text: "View checks" } &&
            item.DataContext is GaiaCode.ViewModels.RelatedRepositoryRow { IsCurrent: true });
        InvokeButton(check);
        await AwaitVoiceAsync(() => View.SelectedItem == ChecksTab && !RelatedGroup.IsExpanded, "Inspect primary checks");
        InvokeButton(RepositoryListButton);
        await Task.Delay(450);
        var buttons = Descendants<Button>(RelatedRows).Where(item => item.Name == "OpenRepository" &&
            item.DataContext is GaiaCode.ViewModels.RelatedRepositoryRow { IsCurrent: false }).ToArray();
        Ensure(buttons.Length == 2);
        var links = Descendants<HyperlinkButton>(RelatedRows).Where(item => item.Visibility == Visibility.Visible).ToArray();
        Ensure(links.Length == 3 && links.All(link => link.NavigateUri == null));
        InvokeButton(buttons[0]);
        for (var i = 0; i < 120 && (busy || detail?.Id != child.Id); i++)
            await Task.Delay(50);
        Ensure(!busy && detail?.Id == child.Id && RelatedGroup.Visibility == Visibility.Collapsed);
    }

    private static void VerifyReplyLinks()
    {
        const string target = "https://github.com/example/calendar/pull/7";
        const string mismatch = "[Calendar #7](" + target + ")";
        const string external = "[Notes](https://example.org/notes)";
        var reply = new Controls.ReplyText
        {
            Text = $"Workspace checks passed.\r\n\r\n- [example/calendar #7]({target})\r\n- {mismatch}\r\n- {external}"
        };
        var list = (TextBlock)((StackPanel)reply.Content).Children[1];
        var links = list.Inlines.OfType<Hyperlink>().ToArray();
        Ensure(links.Length == 2);
        var link = links[0];
        Ensure(link.NavigateUri?.AbsoluteUri == target);
        Ensure(link.Inlines.OfType<Run>().Single().Text == "example/calendar #7");
        var literal = list.Inlines.OfType<Run>().Select(run => run.Text).ToArray();
        Ensure(literal.Contains($"Calendar #7 ({target})"));
        Ensure(links[1].NavigateUri == null && links[1].Inlines.OfType<Run>().Single().Text == "Notes");
        Ensure(AutomationProperties.GetHelpText(links[1]) == "https://example.org/notes");

        reply.Text = "Read [the guide](https://example.org/guide) first.";
        var single = (TextBlock)((StackPanel)reply.Content).Children.Single();
        var guide = single.Inlines.OfType<Hyperlink>().Single();
        Ensure(guide.NavigateUri == null && guide.Inlines.OfType<Run>().Single().Text == "the guide");
        Ensure(AutomationProperties.GetName(guide).Contains("example.org"));
        reply.Text = "1. [**Release** notes](https://example.org/notes)\n2. [Local](file:///calendar.md)";
        var ordered = (TextBlock)((StackPanel)reply.Content).Children.Single();
        Ensure(ordered.Inlines.OfType<Hyperlink>().Single().Inlines.OfType<Run>().Single().Text == "Release notes");
        Ensure(ordered.Inlines.OfType<Run>().Any(run => run.Text == "Local (file:///calendar.md)"));
        reply.Text = "`[sample](https://example.org)` and ![image](https://example.org/image.png)";
        var inert = (TextBlock)((StackPanel)reply.Content).Children.Single();
        Ensure(!inert.Inlines.OfType<Hyperlink>().Any());
        reply.Text = "One.\r\n\r\nTwo.\n\n- Three\n- Four";
        var blocks = (StackPanel)reply.Content;
        Ensure(blocks.Children.Count == 3 && blocks.Spacing > 0);
        Ensure(((TextBlock)blocks.Children[2]).Inlines.OfType<LineBreak>().Count() == 1);
    }

    private void VerifyGrantDestination()
    {
        var form = new Controls.RepositoryAccess(this);
        var options = (Expander)form.FindName("CheckSettings");
        var destination = (TextBox)form.FindName("GitHubRepository");
        destination.Text = "sample/calendar";
        Ensure(form.Read().GitHubRepository.Length == 0);
        options.IsExpanded = true;
        Ensure(form.Read().GitHubRepository == destination.Text);
        Ensure(Explain(form.Read()).Contains("github.com/sample/calendar"));
        var scope = (ComboBox)form.FindName("Scope");
        scope.SelectedIndex = 1;
        Ensure(form.Read().Folder && form.Read().GitHubRepository.Length == 0);
        Ensure(((Grid)form.FindName("ParentPicker")).Visibility == Visibility.Visible);
        Ensure(((StackPanel)form.FindName("ExportSettings")).Visibility == Visibility.Collapsed);
        options.IsExpanded = true;
        Ensure(form.Read().GitHubRepository.Length == 0);
        var mode = (SelectorBar)form.FindName("Mode");
        mode.SelectedItem = mode.Items[1];
        Ensure(form.Read().Revoke && form.Read().Folder && form.Read().Arguments().Last() == "--revoke");
        scope.SelectedIndex = 0;
        Ensure(form.Read().Revoke && form.Read().GitHubRepository.Length == 0);
    }

    private async Task VerifyPublicationDialogAsync(string action)
    {
        var session = detail!;
        Ensure(Push.Visibility == Visibility.Visible && (string)Push.Tag == action);
        Ensure(RepositoryMenu.Visibility == Visibility.Visible && !RevisionFlyout.IsOpen && CheckCard.Visibility == Visibility.Visible);
        RevisionFlyout.ShowAt(RepositoryMenu);
        await Task.Delay(350);
        Ensure(RevisionFlyout.IsOpen && Push.ActualHeight > 0);
        if (SmokeCapture && action == "ready") await RenderProofAsync("git-menu", ReviewActions, true);
        Ensure(OpenPullRequest.Visibility == Show(action is "ready" or "merge"));
        if (session.PullRequest != null) Ensure(OpenPullRequest.NavigateUri.AbsoluteUri == session.PullRequest);
        var confirmation = ActAsync(action);
        var dialog = await WaitForWorkflowDialogAsync(confirmation);
        Ensure(dialog.DefaultButton == ContentDialogButton.Close);
        Ensure(dialog.RequestedTheme == Frame.ActualTheme);
        var content = ((StackPanel)((ScrollViewer)dialog.Content).Content).Children;
        var summary = content.OfType<TextBlock>().Single().Text;
        Ensure(summary.Contains(session.Destination!) && summary.Contains(session.CommitSha!) && summary.Contains(session.Branch));
        if (action is "draft" or "merge")
        {
            var input = content.OfType<TextBox>().Single();
            Ensure(!dialog.IsPrimaryButtonEnabled);
            input.Text = "main";
            await Task.Delay(100);
            Ensure(dialog.IsPrimaryButtonEnabled == (action == "draft"));
            input.Text = action == "draft" ? "Calendar layout" : session.Branch;
            await Task.Delay(100);
        }

        Ensure(dialog.IsPrimaryButtonEnabled);
        if (SmokeCapture) await CaptureAsync($"publication-{action}", ElementTheme.Dark, dialog);
        if (action == "merge")
            dialog.Hide();
        else
        {
            var primary = LinkedButtons(dialog).Single(button => button.Name == WorkflowPrimary);
            var peer = new ButtonAutomationPeer(primary);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        }
        await confirmation.WaitAsync(TimeSpan.FromSeconds(8));
        Ensure(!requiresRefresh && detail?.Version == session.Version + (action == "merge" ? 0 : 1));
    }
}
#endif
