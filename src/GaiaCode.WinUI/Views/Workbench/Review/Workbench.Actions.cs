using GaiaCode.Models;
using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task<bool> MayLeaveAsync()
    {
        if (resume != null)
            return await ConfirmAsync("Forget this workspace?", "Any drafts held for reconnection will be discarded.", "Forget");
        if (group != null)
            await StoreGroupAsync(debounce: false);

        if (!dirty && !ViewModel.Attachments.HasItems && string.IsNullOrWhiteSpace(Comment.Text) && string.IsNullOrWhiteSpace(Prompt.Text) &&
            string.IsNullOrWhiteSpace(Command.Text) && string.IsNullOrWhiteSpace(Question.Text) &&
            (group != null || string.IsNullOrWhiteSpace(AgentAnswer.Text))) return true;

        if (!await ConfirmAsync("Discard unsaved changes?", "Any unsaved file edits or drafts will be lost.", "Discard"))
            return false;

        return await RemoveDraftAsync();
    }

    private async Task<bool> ConfirmAsync(string title, string text, string accept, TextBox? message = null)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (message != null) panel.Children.Add(message);
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 380 },
            XamlRoot = Frame.XamlRoot,
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonText = accept,
            CloseButtonText = "Cancel",
            IsPrimaryButtonEnabled = message == null
        };
        if (message != null)
            message.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(message.Text);

        return await dialog.ShowAsync() == ContentDialogResult.Primary && !closed;
    }

    private sealed record TurnRequest(string? Id, long? Version, string? Target, string? Model, CodeReasoning Reasoning,
        string? Base, string Text, bool Debug, CodePermissions? Grants, string Media, string? Delegation, string? AgentWorkspace);

    private async void Submit(object sender, RoutedEventArgs args)
    {
        if (access?.CanCreate != true || string.IsNullOrWhiteSpace(Prompt.Text) || detail is { CanContinue: false, CanQueue: false } ||
            !UpdateAttachments()) return;
        var target = detail == null ? Target.SelectedItem as CodeTarget : null;
        if (detail == null && target == null) return;
        var model = access.CanChooseModel(detail) ? Generation.Model : null;
        if (model != null && access.SelectModel(model) != model) return;
        var reasoning = ViewModel.Reasoning.ForRequest(access, ActiveModel);
        var project = detail == null ? CurrentProject : null;
        var prompt = Prompt.Text.Trim();
        var debug = CanChoosePermissions && PermissionTarget?.AgentDebug == true && AgentDebug.IsChecked == true;
        var grants = RequestedPermissions();
        var delegation = RequestedDelegation;
        var workspace = RequestedAgentWorkspace;
        await GuardedAsync(async () =>
        {
            string? expected = null;
            if (target?.Local == true)
            {
                var snapshot = await connection!.RepositoryStatusAsync(target.Id);
                var description = DescribeBranch(target, snapshot, model ?? access.Model, workspace);
                if (!await ConfirmAsync("Start in a new worktree?", description, "Start")) return;
                expected = snapshot.Base;
            }

            var files = ViewModel.Attachments.Items.Select(item => item.File.Id).ToArray();
            if (files.Length > 0 && !await UploadAttachmentsAsync()) return;
            var request = new TurnRequest(detail?.Id, detail?.Version, target?.Id, model, reasoning,
                expected, prompt, debug, grants, string.Join(",", files), delegation, workspace);
            var key = lastTurn is { } last && last.Request == request ? last.Key : Guid.NewGuid();
            lastTurn = (request, key);
            var next = detail switch
            {
                { } prior => await connection!.Sessions.SubmitTurnAsync(prior.Id, key, prior.Version,
                    prompt, model, prior.CanQueue ? prior.Attempt : null, reasoning, debug, grants, files, default),
                null when expected != null => await connection!.CreateLocalTurnAsync(
                    key, target!.Id, prompt, model, expected, reasoning, debug, grants, files, delegation, workspace, default),
                _ => await connection!.Sessions.CreateTurnAsync(
                    key, target!.Id, prompt, model, reasoning, debug, grants, files, delegation, workspace, default)
            };
            lastTurn = null;
            permissionOwner = null;
            ViewModel.Attachments.Clear();
            Prompt.Text = "";
            ResetFiles();
            Accept(next);
            if (target == null)
                ReturnToLatest();
            else
                await OrganizeNewSessionAsync(next.Id, project);
        }, submitting: true);
    }

    // Creating a session and organizing it are separate operations. A failed move
    // must never make a successful task submission look like it needs retrying.
    private async Task OrganizeNewSessionAsync(string id, ProjectChoice? project)
    {
        Search.Text = "";
        if (project is not { Id.Length: > 0 } || navigator.Projects == null)
        {
            SelectAllSessions();
            return;
        }

        try
        {
            var result = await connection!.AssignSessionAsync(navigator.Projects.Version, id, project.Id);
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

    private async void AddComment(object sender, RoutedEventArgs args) => await ActAsync("comment");

    private async void CommitClick(object sender, RoutedEventArgs args) => await ActAsync("commit");

    private async void PushClick(object sender, RoutedEventArgs args) => await ActAsync("push");

    private Task ActAsync(string action) => GuardedAsync(async () =>
    {
        if (connection == null || detail == null || access?.Allows(detail, action) != true || dirty) return;
        string? body = null;
        if (action == "recover" &&
            !await ConfirmAsync("Verify retained checkout?", $"{detail.Repository} · {detail.Host}\n{detail.Branch}\nReview  {detail.Review?.Revision}\n\nVerify the retained files against this review. No interrupted command or queued follow-up will run again.", "Verify")) return;
        if (action == "comment")
        {
            body = Comment.Text.Trim();
            if (body.Length == 0) return;
        }

        if (action is "commit" or "push")
        {
            if (action == "push" && detail.Github == true) return;
            await VerifyLocalAsync();
            if (stale) return;
        }

        var target = detail.PublicationSummary;
        if (action == "commit")
        {
            if (CanStage && (await connection.DiffAsync(detail.Id, "staged")).Files is { Length: > 0 } &&
                (await connection.DiffAsync(detail.Id, "unstaged")).Files is { Length: > 0 })
            {
                Warn("Only part of this checkout is staged. Stage all remaining changes or unstage everything before committing the reviewed revision.");
                return;
            }
            var note = new TextBox { Header = "Commit message", MaxLength = 500 };
            if (!await ConfirmAsync("Commit all reviewed changes?", $"{target}\nPushing requires separate approval.", "Commit", note)) return;
            body = note.Text.Trim();
        }
        else if (action == "push" &&
            !await ConfirmAsync("Push the reviewed commit?", $"{target}\n{detail.CommitSha}\nDestination: {detail.Destination}", "Push"))
            return;

        var result = await connection.Sessions.ActAsync(Guid.NewGuid(), detail, action, body);
        if (action == "comment") Comment.Text = "";
        else ResetFiles();
        Accept(result);
    });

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
        if (View.SelectedItem == TerminalTab && shell?.Dap == true)
            DebugPanel.ShowSnapshot(shell, $"{pairedEndpoint}\n{shellSession}");
        if (View.SelectedItem == SideTab) await GuardedAsync(LoadSideAsync);
        if (View.SelectedItem == FilesTab && Paths.ItemsSource == null)
            await LoadFilesAsync();
    }

    private bool Interactive => access?.CanEdit(detail) == true;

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
        if (dirty && opened != null && opened.Path != path)
        {
            if (!CanSwitchFile || CurrentDraft is not { } key) return;
            if (!await PersistDraftAsync(key, debounce: false) || !Current()) return;
            protectedTabs.Add(opened.Path);
            editedDraft = null;
        }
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

    private void Edited(object sender, TextChangedEventArgs args)
    {
        if (opened != null) MeasureEdit();
    }

    // WinUI normalizes incoming line endings. Keep the original file's newline convention on save.
    private string EditedText() => Source.Text.ReplaceLineEndings(
        opened?.Content.Contains("\r\n", StringComparison.Ordinal) == true ? "\r\n" : "\n");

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
        if (mergeDraft != null && (!CanUseTerminal || access?.MergePreview != true ||
            MergeResolution.HasMarkers(Source.Text) || mergeDraft.Revision != opened.Revision || mergeDraft.Path != path)) return;
        var saved = mergeDraft == null
            ? await connection.SaveAsync(detail.Id, Guid.NewGuid(), detail.Version, opened, EditedText())
            : await connection.Sessions.SaveMergeAsync(access!, detail, Guid.NewGuid(), mergeDraft, EditedText());
        await RemoveDraftAsync();
        mergeDraft = null;
        Accept(saved);
        if (Interactive)
            await ReadFileAsync(path);
        else
            ResetFiles();
    }

    private bool CanUseTerminal => access?.CanUseTerminal(detail) == true;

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
