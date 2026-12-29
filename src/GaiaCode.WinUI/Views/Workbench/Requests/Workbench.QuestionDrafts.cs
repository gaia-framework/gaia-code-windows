using Gaia.Sdk.Code;
using GaiaCode.Services;
using GaiaCode.ViewModels;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly Dictionary<(string Id, string? Target), QuestionGroup> windowGroups = [];
    private readonly WorkbenchOperation writingGroup = new();

    private EditorFile? GroupFile => detail == null ? null : AccountScope?.Questions(detail.Id, detail.TargetId);

    private void GroupEdited()
    {
        if (group != null && GroupFile != null)
            _ = StoreGroupAsync(debounce: true);
    }

    private async Task<bool> StoreGroupAsync(bool debounce)
    {
        var cancellation = writingGroup.CancelAsync();
        if (group is not { } current || detail is not { } task)
        {
            await cancellation;
            return true;
        }

        var file = GroupFile;
        if (file == null)
        {
            // Older servers provide no account draft scope. Keep answers only in this paired window.
            if (current.HasLocalChanges)
                windowGroups[(task.Id, task.TargetId)] = current;
            await cancellation;
            return !current.HasLocalChanges;
        }

        using var pending = writingGroup.Start();
        try
        {
            await cancellation;
            pending.Token.ThrowIfCancellationRequested();
            if (debounce)
                await Task.Delay(300, pending.Token);

            if (closed || !ReferenceEquals(group, current) || file != GroupFile)
                return false;

            if (current.HasLocalChanges)
                await drafts.StoreAsync(file, current.Capture(file, DateTimeOffset.UtcNow), pending.Token);
            else
                await drafts.RemoveAsync(file);

            windowGroups.Remove((task.Id, task.TargetId));
            return true;
        }
        catch (OperationCanceledException) when (pending.Token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (StorageFailure(error))
        {
            if (!closed && ReferenceEquals(group, current))
            {
                windowGroups[(task.Id, task.TargetId)] = current;
                Warn("Windows could not protect your replies. They are available only in this window.");
            }

            return false;
        }
    }

    private async Task RestoreQuestionGroupAsync(CodeSession task)
    {
        var file = GroupFile;
        var key = (task.Id, task.TargetId);
        if (task.Question == null && task.Approval != null) return;

        if (windowGroups.Remove(key, out var prior) && task.Question != null && prior.Merge(task.Question))
        {
            group = prior;
            ShowGroupPage();
            return;
        }

        if (file == null) return;

        var current = group;
        try
        {
            var saved = await drafts.ReadAsync(file, DateTimeOffset.UtcNow);
            if (saved == null || closed || !ReferenceEquals(task, detail) || current != group || current?.HasUserInput == true)
                return;

            if (current != null && current.Restore(saved))
            {
                ShowGroupPage();
                ScrollToQuestion();
            }
            else
            {
                await drafts.RemoveAsync(file);
            }
        }
        catch (Exception error) when (StorageFailure(error))
        {
            if (!closed && ReferenceEquals(task, detail))
                Warn("Windows could not restore the saved replies. Check each question before submitting.");
        }
    }

    private async Task EndGroupAsync(EditorFile? file, string session, string? target)
    {
        windowGroups.Remove((session, target));
        try
        {
            await Task.WhenAll(writingGroup.CancelAsync(),
                file == null ? Task.CompletedTask : drafts.RemoveAsync(file));
        }
        catch (Exception error) when (StorageFailure(error))
        {
            if (!closed)
                Warn("Windows could not remove the old encrypted replies. They will not apply to another question.");
        }
    }
}
