using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Owns the selected session and its lightweight navigation index.</summary>
public sealed partial class WorkbenchViewModel : ObservableObject
{
    public Navigator Navigator { get; } = new();
    public CheckoutSettings Checkout { get; } = new();
    public ReviewViewModel Review { get; } = new();
    public CodeModelChoice ModelChoice { get; } = new();
    public ReasoningChoice Reasoning { get; } = new();
    public PromptAttachments Attachments { get; } = new();

    [ObservableProperty]
    public partial CodeSession[] Sessions { get; private set; } = [];

    [ObservableProperty]
    public partial CodeSession? Current { get; private set; }

    [ObservableProperty]
    public partial ConversationViewModel Conversation { get; private set; } = new(null);

    [ObservableProperty]
    public partial RelatedRepositories Related { get; private set; } = new(null);

    public bool CanVerifyWorktree(CodeCapabilities? access)
    {
        if (access is not { WorktreeStatus: true, Targets: { } targets } || Current?.TargetId is not { } id ||
            !targets.Any(target => target.Id == id && target.Local))
            return false;

        // A failed check can be verified without granting interactive access to the checkout.
        return access.CanRetryCheck(Current) ||
            Current is { Review: not null, Version: > 0 } && access.CanEdit(Current);
    }

    public void SetPrimaryWorktreeStale(bool stale)
    {
        if (Related.Visible && Related.Stale != stale)
            Related = new(Current, stale);
    }

    public void ReplaceSessions(IEnumerable<CodeSession> sessions)
        => Sessions = sessions.Select(SummaryOnly).ToArray();

    public void Accept(CodeSession snapshot)
    {
        var prior = Current?.Id == snapshot.Id ? Conversation : null;
        // Validate the incoming tail before publishing any part of this session.
        var conversation = new ConversationViewModel(snapshot, prior);
        UpdateSummary(snapshot);
        Related = new(snapshot);
        Current = snapshot;
        Conversation = conversation;
    }

    /// <summary>Check a task before the window releases the previous workspace and its controls.</summary>
    public void ValidateSelection(CodeSession snapshot)
    {
        CurrentSummary(snapshot);
        ConversationViewModel.ValidateHistory(snapshot);
    }

    private CodeSession? CurrentSummary(CodeSession snapshot)
    {
        var current = Array.Find(Sessions, item => item.Id == snapshot.Id);
        if (Current is { } selected && selected.Id == snapshot.Id && selected.Version > snapshot.Version ||
            current?.Version > snapshot.Version)
            throw new InvalidDataException("Stale session.");

        return current;
    }

    /// <summary>Refresh a sidebar row without switching away from an open session or its drafts.</summary>
    public void UpdateSummary(CodeSession snapshot)
    {
        var current = CurrentSummary(snapshot);
        var summary = SummaryOnly(snapshot);
        if (summary == current) return;

        Sessions = Sessions.Where(item => item.Id != snapshot.Id)
            .Append(summary)
            .OrderByDescending(item => item.UpdatedAt).ToArray();
    }

    // A single summary request keeps other running tasks current. Never replace the
    // selected conversation or resurrect a session removed by a concurrent refresh.
    public bool UpdateBackgroundSessions(IEnumerable<CodeSession> incoming)
    {
        var updates = incoming.ToDictionary(session => session.Id, StringComparer.Ordinal);
        CodeSession[]? changed = null;
        for (var index = 0; index < Sessions.Length; index++)
        {
            var session = Sessions[index];
            if (!session.InProgress || session.Id == Current?.Id ||
                !updates.TryGetValue(session.Id, out var next) || next.Version < session.Version ||
                next.Version == session.Version && next.UpdatedAt <= session.UpdatedAt)
                continue;

            changed ??= (CodeSession[])Sessions.Clone();
            changed[index] = SummaryOnly(next);
        }

        if (changed == null) return false;

        Sessions = changed;
        return true;
    }

    public void ClearSelection()
    {
        Checkout.Clear();
        Attachments.Clear();
        Current = null;
        Related = new(null);
        Conversation = new(null);
    }

    public void Disconnect()
    {
        ClearSelection();
        Sessions = [];
        Navigator.Load(null);
        Review.Replace(null, "branch");
    }

    private static CodeSession SummaryOnly(CodeSession session) => session with
    {
        Review = null,
        RelatedTasks = null,
        DebugEvidence = null,
        Comments = null,
        Message = null,
        History = null,
        Steering = null,
        Checkpoints = null,
        // A live voice draft can change without advancing the task version.
        // Only the open conversation needs the choices and individual replies.
        Question = session.Question is { } question ? question with { Options = [], Items = null } : null,
        Approval = session.Approval is { } approval ? approval with { Tools = [] } : null,
        QueuedPrompt = null,
        QueuedAttachments = null
    };
}
