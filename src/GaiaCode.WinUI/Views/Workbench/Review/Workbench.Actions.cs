using GaiaCode.Models;
using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task<bool> MayLeaveAsync(bool keepMessage = false)
    {
        if (resume != null)
            return await ConfirmAsync("Forget this workspace?", "Any drafts held for reconnection will be discarded.", "Forget");
        if (group != null)
            await StoreGroupAsync(debounce: false);

        if (!dirty && !ViewModel.Attachments.HasItems && string.IsNullOrWhiteSpace(Comment.Text) && (keepMessage || string.IsNullOrWhiteSpace(Prompt.Text)) &&
            string.IsNullOrWhiteSpace(TaskBranch.Text) && string.IsNullOrWhiteSpace(Command.Text) &&
            string.IsNullOrWhiteSpace(Question.Text) &&
            (group != null || string.IsNullOrWhiteSpace(AgentAnswer.Text))) return true;

        if (!await ConfirmAsync("Discard unsaved changes?", "Any unsaved file edits or drafts will be lost.", "Discard"))
            return false;

        return await RemoveDraftAsync();
    }

    private async Task<bool> ConfirmAsync(string title, string text, string accept, TextBox? message = null, string? exact = null)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (message != null) panel.Children.Add(message);
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 380 },
            XamlRoot = Frame.XamlRoot,
            RequestedTheme = Frame.ActualTheme,
            CornerRadius = new CornerRadius(10),
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonText = accept,
            CloseButtonText = "Cancel",
            IsPrimaryButtonEnabled = message == null
        };
        if (message != null)
            message.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(message.Text) &&
                (exact == null || message.Text == exact);

        return await dialog.ShowAsync() == ContentDialogResult.Primary && !closed;
    }

    private sealed record TurnRequest(string? Id, long? Version, string? Target, string? Model, CodeReasoning Reasoning,
        string? Base, string Text, bool Debug, CodePermissions? Grants, string Media, string? Delegation, string? AgentWorkspace,
        string? BranchName, string? GithubHead, CodeCheckoutOptions? Checkout);

    private bool TryTaskBranch(CodeTarget target, out string? branchName)
    {
        var choice = BranchSelection(target);
        branchName = choice.Name;
        if (Checkout.Issue(target, access) is { } issue)
        {
            Warn(issue);
            return false;
        }
        if (choice.Issue == null) return true;
        Warn(choice.Issue);
        if (BranchOptions.IsLoaded && !BranchFlyout.IsOpen) BranchFlyout.ShowAt(BranchOptions);
        return false;
    }

    private async void Submit(object sender, RoutedEventArgs args)
    {
        if (access is not { CanCreate: true } || connection is not { } peer || !CanSubmitDraft()) return;
        if (!CanSendToSelection) return;
        var target = ChoosingRepository ? Target.SelectedItem as CodeTarget : null;
        string? branchName = null;
        if (target != null && !TryTaskBranch(target, out branchName)) return;
        var model = access.CanChooseModel(detail) ? Generation.Model : null;
        if (model != null && access.SelectModel(model) != model) return;
        var reasoning = ViewModel.Reasoning.ForRequest(access, ActiveModel);
        var project = detail == null ? CurrentProject : null;
        var prompt = Prompt.Text.Trim();
        var debug = CanChoosePermissions && PermissionTarget?.AgentDebug is true && AgentDebug.IsChecked is true;
        var grants = RequestedPermissions();
        var delegation = RequestedDelegation;
        var workspace = RequestedAgentWorkspace;
        var files = ViewModel.Attachments.Items.Select(item => item.File.Id).ToArray();
        var request = new TurnRequest(detail?.Id, detail?.Version, target?.Id, model, reasoning,
            null, prompt, debug, grants, string.Join(",", files), delegation, workspace, branchName,
            PublicationAction.ComposerHead(detail), target == null ? null : Checkout.Value);
        await GuardedAsync(() => PrepareTurnAsync(peer, target, request, files, project), submitting: true);
    }

    private async Task PrepareTurnAsync(CodeConnection peer, CodeTarget? target, TurnRequest request,
        Guid[] files, ProjectChoice? project)
    {
        if (!TurnStillCurrent(peer, target, request) || access == null) return;
        if (target?.Local is true)
        {
            var start = request.Checkout?.BaseBranch;
            var snapshot = await peer.RepositoryStatusForBranchAsync(target.Id, start);
            var description = DescribeBranch(target with { Branch = start ?? target.Branch }, snapshot,
                request.Model ?? access.Model, request.AgentWorkspace, request.BranchName);
            if (!TurnStillCurrent(peer, target, request)) return;
            if (!await ConfirmWorktreeAsync(request, description))
            {
                if (request.Checkout?.AccessMode == "full" && TurnStillCurrent(peer, target, request))
                    ResetFullAccess(target);
                return;
            }
            request = request with { Base = snapshot.Base };
        }

        if (!TurnStillCurrent(peer, target, request)) return;
        if (files.Length > 0 && !await UploadAttachmentsAsync()) return;
        if (TurnStillCurrent(peer, target, request)) await PostTurnAsync(peer, request, files, project);
    }

    private bool TurnStillCurrent(CodeConnection peer, CodeTarget? target, TurnRequest request) =>
        !closed && connection == peer && detail?.Id == request.Id && detail?.Version == request.Version &&
        (target == null || (ReferenceEquals(target, Target.SelectedItem) && Checkout.Value == request.Checkout));

    private Task<bool> ConfirmWorktreeAsync(TurnRequest request, string description)
    {
        if (request.Checkout?.AccessMode != "full")
            return ConfirmAsync("Start in a new worktree?", description, "Start");

        var input = new TextBox { Header = "Type FULL to confirm", IsSpellCheckEnabled = false };
        return ConfirmAsync("Start with full access?", CheckoutSettings.FullWarning + "\n\n" + description,
            "Start with full access", input, "FULL");
    }

    private void ResetFullAccess(CodeTarget target)
    {
        Checkout.ResetAccess(target);
        UpdatePermissions();
        RefreshBranchOptions();
    }

    private bool CanSubmitDraft() => !string.IsNullOrWhiteSpace(Prompt.Text) &&
        detail is not { CanContinue: false, CanQueue: false } && UpdateAttachments();

    private async Task PostTurnAsync(CodeConnection peer, TurnRequest request, Guid[] files, ProjectChoice? project)
    {
        var capabilities = access ?? throw new InvalidOperationException("Reconnect to send this turn.");
        var key = lastTurn is { } last && last.Request == request ? last.Key : Guid.NewGuid();
        lastTurn = (request, key);

        var options = new CodeTurnOptions(request.Model, request.Reasoning, request.Debug, request.Grants)
        {
            AttachmentIds = files,
            GithubHead = request.GithubHead
        };
        var agents = new CodeAgentOptions(request.Delegation, request.AgentWorkspace)
        {
            BranchName = request.BranchName,
            Checkout = request.Checkout
        };
        var next = detail switch
        {
            { ChatOnly: true } chat when request.Target != null => await peer.Sessions.AttachRepositoryAsync(
                capabilities, chat, key, new(request.Target, request.BranchName, request.Checkout, request.Base),
                request.Text, new(request.Model, request.Reasoning)),
            { } prior => await peer.Sessions.SubmitTurnAsync(prior.Id, key, prior.Version,
                request.Text, options, prior.CanQueue ? prior.Attempt : null),
            _ when request.Target == null && ChatWithoutRepository => await peer.Sessions.StartChatAsync(
                capabilities, key, request.Text, new(request.Model, request.Reasoning)),
            _ when request.Target == null => throw new InvalidDataException("Choose a repository to start a task."),
            _ when request.Base != null => await peer.CreateLocalTurnAsync(
                key, request.Target, request.Text, request.Base, options, agents),
            _ => await peer.Sessions.CreateTurnAsync(key, request.Target, request.Text, options, agents)
        };

        lastTurn = null;
        permissionOwner = null;
        ViewModel.Attachments.Clear();
        Prompt.Text = "";
        TaskBranch.Text = "";
        ResetFiles();
        useRepository = false;
        Accept(next);
        if (request.Id != null)
            ReturnToLatest();
        else
            await OrganizeNewSessionAsync(next.Id, project);
    }

    // Creating a session and organizing it are separate operations. A failed move
    // must never make a successful task submission look like it needs retrying.
    private async Task OrganizeNewSessionAsync(string id, ProjectChoice? project)
    {
        Search.Text = "";
        if (project is not { Id.Length: > 0 } || navigator.Projects == null || connection == null)
        {
            SelectAllSessions();
            return;
        }

        try
        {
            var result = await connection.AssignSessionAsync(navigator.Projects.Version, id, project.Id);
            navigator.Load(result);
            RefreshProjects();
        }
        catch (Exception error) when (error is GaiaApiException { StatusCode: HttpStatusCode.Conflict }
            or HttpRequestException { StatusCode: null or HttpStatusCode.Conflict } or OperationCanceledException)
        {
            SelectAllSessions();
            Warn("Session started. Refresh to check its project before moving it again.");
        }
    }

    private async void InspectRetainedClick(object sender, RoutedEventArgs args) => await ActAsync("snapshot");

    private async void RecoverClick(object sender, RoutedEventArgs args) => await ActAsync("recover");

    private async void RunChecks(object sender, RoutedEventArgs args) => await ActAsync("rerun");

    private const string CommentAction = "comment";
    private const string CommitAction = "commit";

    private void UpdateRevisionActions(CodeSession? session)
    {
        ToggleComment.Visibility = Show(access?.Allows(session, CommentAction) ?? false);
        Rerun.Visibility = Show(access?.Allows(session, "rerun") ?? false);
        Commit.Visibility = Show(access?.Allows(session, CommitAction) ?? false);
        var next = PublicationAction.For(access, session);
        Push.Tag = next?.Action;
        Push.Content = next == null ? "" : $"{next.Label}…";
        Push.Visibility = Show(next != null);
        RenderPublication(session, next);
        UpdateCommentEditor();
    }

    private (string? Session, Uri? Link) publicationGroup;

    private void RenderPublication(CodeSession? session, PublicationAction? next)
    {
        var pullRequest = PullRequestSummary.For(session);
        var status = pullRequest?.Title ?? PublicationAction.Status(session);
        var link = pullRequest?.Link;
        if (publicationGroup != (session?.Id, link))
        {
            publicationGroup = (session?.Id, link);
            RevisionFlyout.Hide();
        }
        PublicationStatus.Text = pullRequest?.ShortHead is { Length: > 0 } head ? $"{status} · {head}" : status;
        PublicationStatus.Visibility = Show(status.Length > 0);
        PublicationTarget.Text = session?.Destination ?? "";
        PublicationTarget.Visibility = Show(PublicationTarget.Text.Length > 0);
        OpenPullRequest.NavigateUri = link;
        OpenPullRequest.Content = "Open on GitHub";
        OpenPullRequest.Visibility = Show(link != null);
        RepositoryMenu.Visibility = Show(next != null || link != null || status.Length > 0 ||
            ReviewActions.Children.OfType<Microsoft.UI.Xaml.Controls.Primitives.ButtonBase>()
                .Any(item => item.Visibility == Visibility.Visible));
    }

    private void UpdateCommentEditor()
    {
        var open = this.ToggleComment.Visibility == Visibility.Visible && ToggleComment.IsChecked.GetValueOrDefault();
        CommentForm.Visibility = Show(open);
        ToggleComment.Content = !open && !string.IsNullOrWhiteSpace(Comment.Text) ? "Edit note" : "Session note";
    }

    private void ToggleReviewComment(object sender, RoutedEventArgs args)
    {
        RevisionFlyout.Hide();
        UpdateCommentEditor();
        if (CommentForm.Visibility == Visibility.Visible)
        {
            Comment.Focus(FocusState.Programmatic);
            Comment.StartBringIntoView();
        }
    }

    private async void AddComment(object sender, RoutedEventArgs args) => await ActAsync(CommentAction);

    private async void CommitClick(object sender, RoutedEventArgs args) => await ActAsync(CommitAction);

    private async void PushClick(object sender, RoutedEventArgs args)
    {
        if (Push.Tag is string action && action == PublicationAction.For(access, detail)?.Action)
            await ActAsync(action);
    }

    private Task ActAsync(string action)
    {
        RevisionFlyout.Hide();
        return GuardedAsync(() => ApplyReviewActionAsync(action));
    }

    private bool ActionAllowed(CodeSession session, string action) =>
        !dirty && access != null && access.Allows(session, action);

    private bool ReviewStillCurrent(CodeConnection peer, CodeSession session, string action) =>
        !closed && connection == peer && detail == session && ActionAllowed(session, action);

    private async Task ApplyReviewActionAsync(string action)
    {
        if (connection is not { } peer || detail is not { } session || !ActionAllowed(session, action)) return;
        string? body = null;
        if (action == "recover" &&
            !await ConfirmAsync("Verify retained checkout?", $"{detail.Repository} · {detail.Host}\n{detail.Branch}\nReview  {detail.Review?.Revision}\n\nVerify the retained files against this review. No interrupted command or queued follow-up will run again.", "Verify")) return;
        if (action == CommentAction)
        {
            body = Comment.Text.Trim();
            if (body.Length == 0) return;
        }

        if (action is CommitAction or "push" or "draft" or "ready" or "merge")
        {
            var publication = await ConfirmPublicationAsync(session, peer, action);
            if (!publication.Accepted || stale) return;
            body = publication.Message;
        }

        if (!ReviewStillCurrent(peer, session, action)) return;
        var result = await peer.Sessions.ActAsync(Guid.NewGuid(), session, action, body);
        if (action == CommentAction)
        {
            Comment.Text = "";
            ToggleComment.IsChecked = false;
        }
        else ResetFiles();
        Accept(result);
    }

    private async Task<(bool Accepted, string? Message)> ConfirmPublicationAsync(CodeSession session,
        CodeConnection peer, string action)
    {
        await VerifyLocalAsync();
        if (closed || stale || !ReferenceEquals(detail, session) || connection != peer) return (false, null);

        if (action != CommitAction) return await ConfirmRemoteActionAsync(session, action);

        if (CanStage && (await peer.DiffAsync(session.Id, "staged")).Files is { Length: > 0 } &&
            (await peer.DiffAsync(session.Id, "unstaged")).Files is { Length: > 0 })
        {
            Warn("Only part of this checkout is staged. Stage all remaining changes or unstage everything before committing the reviewed revision.");
            return (false, null);
        }
        var note = new TextBox { Header = "Commit message", MaxLength = 500 };
        var commit = await ConfirmAsync("Commit all reviewed changes?",
            $"{session.PublicationSummary}\nPushing requires separate approval.", "Commit", note);
        return (commit, note.Text.Trim());
    }

    private async Task<(bool Accepted, string? Message)> ConfirmRemoteActionAsync(CodeSession session, string action)
    {
        var publication = PublicationAction.For(access, session);
        if (publication == null || publication.Action != action) return (false, null);
        var exact = action == "merge" ? session.Branch : null;
        var field = action switch
        {
            "draft" => new TextBox { Header = "Pull request title", MaxLength = 200 },
            "merge" => new TextBox
            {
                Header = "Type the full task branch to confirm",
                PlaceholderText = session.Branch,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false
            },
            _ => null
        };
        var approved = await ConfirmAsync(publication.Prompt, publication.Details, publication.Label, field, exact);
        return (approved && publication == PublicationAction.For(access, detail), exact ?? field?.Text.Trim());
    }

    private void ResetFiles()
    {
        ClearDocuments();
        mergeDraft = null;
        opened = null;
        ClearListing();
        Source.Text = FileStatus.Text = "";
        dirty = false;
        UpdateFileBrowser();
        Source.IsReadOnly = true;
        Discard.Visibility = Save.Visibility = Visibility.Collapsed;
    }

    private void ChooseView() => Observe(ChooseViewAsync(), "Couldn’t update the selected view.");

    private async Task ChooseViewAsync()
    {
        if (rendering || busy || detail == null) return;
        if (paneOpen) requestedPane = true;
        DisplayPanel();
        if (View.SelectedItem == FilesTab) UpdateControls();
        if (View.SelectedItem == AppTab) await DiscoverAppEntriesAsync();
        if (View.SelectedItem == TerminalTab && shell?.Dap is true)
            DebugPanel.ShowSnapshot(shell, $"{pairedEndpoint}\n{shellSession}");
        if (View.SelectedItem == SideTab) await GuardedAsync(LoadSideAsync);
        if (View.SelectedItem == FilesTab && Paths.ItemsSource == null)
            await LoadFilesAsync();
    }

    private bool Interactive => access?.CanEdit(detail) is true;

    private async void FileSelected(object sender, SelectionChangedEventArgs args)
    {
        if (busy || !CanSwitchFile || settingPaths || listing.IsPending || Paths.SelectedItem is not string path) return;
        if (opened?.Path != path) await SwitchDocumentAsync(path);
    }

    private async Task ReadFileAsync(string path, string? fragment = null)
    {
        if (!Interactive || connection is not { } peer || detail is not { } session) return;
        var file = await peer.ReadAsync(session.Id, path);
        bool Current() => !closed && session == detail && peer == connection && peer.ExpiresAt > DateTimeOffset.UtcNow;
        if (!Current()) return;
        if (!await KeepCurrentDraftAsync(path, Current)) return;
        PreviewPage.Reset();
        mergeDraft = null;
        opened = file;
        SelectDocument(file.Path);
        Paths.PlaceholderText = file.Path;
        ToolTipService.SetToolTip(Paths, file.Path);
        Source.Text = file.Content;
        MeasureEdit();
        bool returningToDraft = protectedTabs.Contains(file.Path);
        await OfferDraftAsync(file);
        if (Current() && opened == file)
        {
            if (fragment != null) sourceMode.Remove(file.Path);
            await SetDocumentModeAsync((!dirty || returningToDraft) && !sourceMode.Contains(file.Path), fragment);
        }
        else if (opened == null)
            await SetDocumentModeAsync(false);
    }

    private async Task<bool> KeepCurrentDraftAsync(string path, Func<bool> current)
    {
        if (!dirty || opened == null || opened.Path == path) return true;
        if (!CanSwitchFile || CurrentDraft is not { } key) return false;
        if (!await PersistDraftAsync(key, debounce: false) || !current()) return false;
        protectedTabs.Add(opened.Path);
        editedDraft = null;
        return true;
    }

    private void Edited(object sender, TextChangedEventArgs args)
    {
        if (opened != null) MeasureEdit();
    }

    // WinUI normalizes incoming line endings. Keep the original file's newline convention on save.
    private string EditedText() => Source.Text.ReplaceLineEndings(
        opened?.Content.Contains("\r\n", StringComparison.Ordinal) is true ? "\r\n" : "\n");

    private void MeasureEdit()
    {
        dirty = opened != null && Source.Text.ReplaceLineEndings("\n") != opened.Content.ReplaceLineEndings("\n");
        UpdateEditorStatus();
        UpdateControls();
        TrackDraft();
    }

    private void UpdateEditorStatus()
    {
        FileStatus.Text = (dirty, mergeDraft) switch
        {
            (false, null) => "Up to date",
            (false, _) => "Merge · No changes",
            (true, null) => "Unsaved changes",
            _ => MergeResolution.HasMarkers(Source.Text) ? "Resolve conflict markers to save" : "Unsaved merge"
        };
    }

    private async void Revert(object sender, RoutedEventArgs args)
        => await GuardedAsync(async () =>
        {
            if (opened == null || !await ConfirmAsync("Discard file changes?", opened.Path, "Discard")) return;
            if (!await RemoveDraftAsync())
                return;

            mergeDraft = null;
            Source.Text = opened.Content;
            MeasureEdit();
            if (PreviewPage.Visibility == Visibility.Visible) await SetDocumentModeAsync(true);
        });

    private async void SaveFile(object sender, RoutedEventArgs args)
        => await GuardedAsync(SaveFileAsync);

    private async Task SaveFileAsync()
    {
        if (stale || !Interactive || connection == null || opened == null || detail == null || !dirty) return;
        var path = opened.Path;
        CodeSession saved;
        if (mergeDraft == null)
            saved = await connection.SaveAsync(detail.Id, Guid.NewGuid(), detail.Version, opened, EditedText());
        else
        {
            if (!CanUseTerminal || access?.MergePreview is not true || MergeResolution.HasMarkers(Source.Text) ||
                mergeDraft.Revision != opened.Revision || mergeDraft.Path != path) return;
            saved = await connection.Sessions.SaveMergeAsync(access, detail, Guid.NewGuid(), mergeDraft, EditedText());
        }
        await RemoveDraftAsync();
        mergeDraft = null;
        Accept(saved);
        if (Interactive)
            await ReadFileAsync(path);
        else
            ResetFiles();
    }

    private bool CanUseTerminal => access?.CanUseTerminal(detail) is true;

    private async void ExecuteCommand(object sender, RoutedEventArgs args)
    {
        if (SupportsShell)
        {
            await SubmitLineAsync();
            return;
        }

        if (!CanUseTerminal || detail == null || string.IsNullOrWhiteSpace(Command.Text)) return;
        var command = Command.Text;
        await GuardedAsync(async () =>
        {
            var message = $"{detail.Repository} · {detail.Branch} · {detail.Host}\n\n{command}\n\nThis may change files in the workspace.";
            if (!await ConfirmAsync("Run this command?", message, "Run once")) return;
            await RunCommandAsync(command);
        });
    }

    private async Task RunCommandAsync(string command)
    {
        if (!CanUseTerminal || detail == null || connection == null || dirty) return;
        Command.Text = "";
        Output.Text = "Waiting for a result. The command will not be repeated automatically.";
        var result = await connection.RunAsync(detail.Id, Guid.NewGuid(), detail.Version, command);
        Output.Text = $"Exit code {result.ExitCode}\n\n{result.Output}";
        ResetFiles();
        Accept(result.Session);
    }
}
