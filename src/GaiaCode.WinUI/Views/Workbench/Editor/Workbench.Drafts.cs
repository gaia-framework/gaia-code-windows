using Gaia.Sdk.Code;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Security.Cryptography;
using System.Text.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed class UserProtection : IEditorDraftProtector
    {
        public async Task<byte[]> ProtectAsync(byte[] data)
        {
            var encrypted = await new DataProtectionProvider("LOCAL=user")
                .ProtectAsync(CryptographicBuffer.CreateFromByteArray(data));
            CryptographicBuffer.CopyToByteArray(encrypted, out var bytes);
            return bytes;
        }

        public async Task<byte[]> UnprotectAsync(byte[] data)
        {
            var plain = await new DataProtectionProvider()
                .UnprotectAsync(CryptographicBuffer.CreateFromByteArray(data));
            CryptographicBuffer.CopyToByteArray(plain, out var bytes);
            return bytes;
        }
    }

    private readonly EditorDraftStore drafts = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GAIA Code", "Drafts"),
        new UserProtection());
    private readonly WorkbenchOperation savingDraft = new();
    private EditorFile? editedDraft;

    private EditorScope? AccountScope => EditorScope.Create(pairedEndpoint, access?.DraftScope);

    private EditorFile? CurrentDraft => Interactive && detail != null && opened != null
        ? AccountScope?.File(detail.Id, detail.TargetId, opened.Path) : null;

    private static bool StorageFailure(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or JsonException or CryptographicException or ArgumentException
        or System.Runtime.InteropServices.COMException or InvalidOperationException;

    private void TrackDraft()
    {
        if (!dirty)
        {
            if (editedDraft != null)
                _ = RemoveDraftAsync();

            return;
        }

        if (CurrentDraft is not { } file)
            return;

        editedDraft = file;
        _ = PersistDraftAsync(file, debounce: true);
    }

    private async Task<bool> PersistDraftAsync(EditorFile file, bool debounce)
    {
        using var pending = savingDraft.Replace(out var cancellation);
        try
        {
            await cancellation;
            pending.Token.ThrowIfCancellationRequested();
            if (debounce)
                await Task.Delay(300, pending.Token);

            if (closed || file != CurrentDraft || !dirty || opened == null)
                return false;

            var record = file.Capture(opened, EditedText(), mergeDraft?.MergeRevision, DateTimeOffset.UtcNow);
            await drafts.StoreAsync(file, record, pending.Token);
            if (!closed && !pending.Token.IsCancellationRequested && CurrentDraft == file && mergeDraft == null &&
                PreviewPage.Visibility != Visibility.Visible)
                FileStatus.Text = "Unsaved changes · Encrypted draft on this PC";

            return !pending.Token.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (pending.Token.IsCancellationRequested) { return false; }
        catch (Exception error) when (StorageFailure(error))
        {
            if (!closed && file == CurrentDraft)
                Warn("The draft could not be protected on this PC. Keep the editor open or copy your changes.");

            return false;
        }
    }

    private async Task<bool> RemoveDraftAsync()
    {
        var file = editedDraft;
        editedDraft = null;
        try
        {
            // Queue deletion on the store gate before a new edit can start saving.
            await Task.WhenAll(savingDraft.CancelAsync(),
                file == null ? Task.CompletedTask : drafts.RemoveAsync(file));
            return true;
        }
        catch (Exception error) when (StorageFailure(error))
        {
            if (!closed)
                Warn("Windows could not remove the encrypted copy. It may appear when you reopen this file.");

            return false;
        }
    }

    private async Task EndDraftAccessAsync(bool preserve)
    {
        if (preserve && group != null)
            await StoreGroupAsync(debounce: false);

        windowGroups.Clear();
        editedDraft = null;
        var scope = AccountScope ?? resume?.Scope;
        try
        {
            await Task.WhenAll(writingGroup.CancelAsync(), savingDraft.CancelAsync(),
                preserve || scope == null ? Task.CompletedTask : drafts.ForgetAsync(scope));
        }
        catch (Exception error) when (StorageFailure(error))
        {
            Warn("Windows could not remove saved drafts. They still require access to the same account and file.");
        }
    }

    private async Task<bool> HasInactiveDraftsAsync()
    {
        if (protectedTabs.Count != 0) return true;
        if (AccountScope is not { } scope) return false;
        try { return await drafts.HasDraftsAsync(scope, dirty ? CurrentDraft : null); }
        catch (Exception error) when (StorageFailure(error))
        {
            // Ask before clearing a folder we couldn't inspect.
            return true;
        }
    }

    private async Task<bool> MayCloseWithDraftAsync()
    {
        var unsavedReplies = group?.HasLocalChanges is true && !await StoreGroupAsync(debounce: false);
        if ((unsavedReplies || windowGroups.Count > 0) &&
            !await ConfirmAsync("Close without saving replies?", "Some question drafts are only available in this window.", "Close"))
            return false;

        if (resume != null && (registration == null || resume.Fallback != null))
            return await ConfirmAsync("Close the workspace?", resume.Fallback == null
                ? "Unsent messages will be lost. Encrypted file drafts stay on this PC."
                : "Windows could not protect the pending file edits. Closing will lose them. Pair again to recover them.", "Close");

        if (!dirty || opened == null || CurrentDraft is not { } file)
            return await MayLeaveAsync(keepMessage: registration != null);

        var decision = await new ContentDialog
        {
            XamlRoot = Frame.XamlRoot,
            Title = "Keep your file changes?",
            Content = $"Keep an encrypted draft of {opened.Path} on this PC for up to seven days. " +
                (registration == null ? "Reopen this file after pairing to recover it. Other unsent messages will be discarded." :
                    "Reopen this file to recover it. Your current message draft will also be saved."),
            PrimaryButtonText = "Keep draft",
            SecondaryButtonText = "Discard",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        }.ShowAsync();

        if (decision == ContentDialogResult.Secondary)
            return await RemoveDraftAsync();

        if (decision != ContentDialogResult.Primary)
            return false;

        return await PersistDraftAsync(file, debounce: false);
    }

    private async Task OfferDraftAsync(CodeFile current)
    {
        if (CurrentDraft is not { } file || connection is not { } peer || detail is not { } task || stale)
            return;

        bool Authorized() => !closed && connection == peer && peer.ExpiresAt > DateTimeOffset.UtcNow &&
            CurrentDraft == file && current == opened && !dirty && !stale;

        if (!Authorized())
            return;

        EditorDraft? draft;
        try
        {
            draft = resume?.Fallback is { } pending && pending.Key == file.Key
                ? pending : await drafts.ReadAsync(file, DateTimeOffset.UtcNow);
        }
        catch (Exception error) when (StorageFailure(error))
        {
            // Never let new edits silently replace a protected draft we failed to load.
            if (Authorized())
            {
                DeferDraft();
                Warn("A local draft could not be opened. Reopen the file to retry.");
            }
            return;
        }

        if (!Authorized()) return;
        if (draft == null)
        {
            if (protectedTabs.Remove(current.Path))
                Warn("The stored draft is unavailable or expired. Showing the current workspace file.");
            return;
        }

        await ReviewDraftAsync(current, file, draft, peer, task, Authorized);
    }

    private async Task ReviewDraftAsync(CodeFile current, EditorFile file, EditorDraft draft, CodeConnection peer,
        CodeSession task, Func<bool> authorized)
    {
        bool matches = draft.Matches(current);
        if (protectedTabs.Remove(current.Path) && matches && draft.MergeRevision == null)
        {
            Source.Text = draft.Text;
            MeasureEdit();
            return;
        }
        var decision = await new ContentDialog
        {
            XamlRoot = Frame.XamlRoot,
            Title = matches ? "Recover unsaved changes?" : "The workspace file changed",
            Content = $"{current.Path}\nDraft from {draft.SavedAt.LocalDateTime:g} on this PC.\n\n" +
                (matches ? "Restore to the editor for review. Saving is a separate step."
                    : "This draft is available to copy. It cannot replace a newer file."),
            PrimaryButtonText = matches ? "Restore" : "View draft",
            SecondaryButtonText = "Discard",
            CloseButtonText = "Later",
            DefaultButton = ContentDialogButton.Close
        }.ShowAsync();

        if (!authorized()) return;
        if (decision == ContentDialogResult.Secondary)
        {
            editedDraft = file;
            if (await RemoveDraftAsync())
                return;
        }

        if (decision == ContentDialogResult.Primary)
        {
            await RecoverDraftAsync(current, draft, peer, task, matches, authorized);
            return;
        }
        DeferDraft();
    }

    private async Task RecoverDraftAsync(CodeFile current, EditorDraft draft, CodeConnection peer, CodeSession task,
        bool matches, Func<bool> authorized)
    {
        // Revalidate after the prompt. A grant or file can change while the dialog is open.
        CodeFile fresh;
        try { fresh = await peer.ReadAsync(task.Id, current.Path); }
        catch
        {
            DeferDraft();
            throw;
        }
        if (!authorized()) return;

        CodeMergePreview? merge = null;
        if (matches && fresh == current && draft.MergeRevision != null &&
            CanUseTerminal && access?.MergePreview is true)
        {
            merge = await peer.Sessions.PreviewMergeAsync(access, task, fresh);
            if (!authorized()) return;
        }

        if (matches && fresh == current && draft.MergeRevision == merge?.MergeRevision)
        {
            mergeDraft = merge;
            Source.Text = draft.Text;
            MeasureEdit();
            return;
        }

        await new ContentDialog
        {
            XamlRoot = Frame.XamlRoot,
            Title = "Draft for a different version",
            Content = new TextBox
            {
                Header = "Copy any changes you need. The original file is unchanged.",
                Text = draft.Text,
                IsReadOnly = true,
                AcceptsReturn = true,
                MaxHeight = 320
            },
            CloseButtonText = "Keep draft"
        }.ShowAsync();

        DeferDraft();
    }

    private void DeferDraft()
    {
        // Do not let another edit overwrite a deferred draft without the user's decision.
        editedDraft = null;
        opened = null;
        Source.Text = "";
        FileTabs.SelectedItem = null;
        Paths.SelectedItem = null;
        FileStatus.Text = "Draft kept · Reopen the file to review it.";
    }

#if GAIA_SMOKE
    internal static async Task VerifyProtectedDraftAsync()
    {
        var root = Directory.CreateTempSubdirectory("GAIA-Editor-QA-");
        try
        {
            var original = new CodeFile("Example.cs", "original", "revision");
            var key = EditorScope.Create("https://example.test/api/v1", new string('a', 64))!
                .File("disposable", "qa", original.Path)!;
            var first = new EditorDraftStore(root.FullName, new UserProtection());
            var record = key.Capture(original, "private editor QA", null, DateTimeOffset.UtcNow);
            await first.StoreAsync(key, record);

            var reopened = new EditorDraftStore(root.FullName, new UserProtection());
            var recovered = await reopened.ReadAsync(key, DateTimeOffset.UtcNow);
            if (recovered == null || record != recovered || recovered.Matches(original with { Revision = "newer" }))
                throw new InvalidDataException("Windows editor recovery failed.");

            await reopened.ForgetAsync(key.Scope);
            if (await first.ReadAsync(key, DateTimeOffset.UtcNow) != null)
                throw new InvalidDataException("Windows draft removal failed.");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
#endif
}
