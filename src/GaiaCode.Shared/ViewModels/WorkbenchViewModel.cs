using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Owns the selected session and its lightweight navigation index.</summary>
public sealed partial class WorkbenchViewModel : ObservableObject
{
    public Navigator Navigator { get; } = new();
    public ReviewModel Review { get; } = new();
    public CodeModelChoice ModelChoice { get; } = new();
    public ReasoningChoice Reasoning { get; } = new();

    [ObservableProperty]
    public partial CodeSession[] Sessions { get; private set; } = [];

    [ObservableProperty]
    public partial CodeSession? Current { get; private set; }

    [ObservableProperty]
    public partial ConversationViewModel Conversation { get; private set; } = new(null);

    public void ReplaceSessions(IEnumerable<CodeSession> sessions)
        => Sessions = sessions.Select(SummaryOnly).ToArray();

    public void Accept(CodeSession snapshot)
    {
        UpdateSummary(snapshot);
        var prior = Current?.Id == snapshot.Id ? Conversation : null;
        Current = snapshot;
        Conversation = new(snapshot, prior);
    }

    /// <summary>Refresh a sidebar row without switching away from an open session or its drafts.</summary>
    public void UpdateSummary(CodeSession snapshot)
    {
        if (Current is { } selected && selected.Id == snapshot.Id && selected.Version > snapshot.Version ||
            Sessions.Any(item => item.Id == snapshot.Id && item.Version > snapshot.Version))
            throw new InvalidDataException("Stale session.");

        Sessions = Sessions.Where(item => item.Id != snapshot.Id)
            .Append(SummaryOnly(snapshot))
            .OrderByDescending(item => item.UpdatedAt).ToArray();
    }

    public void ClearSelection()
    {
        Current = null;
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
        DebugEvidence = null,
        Comments = null,
        Message = null,
        History = null,
        Steering = null,
        QueuedPrompt = null
    };
}

/// <summary>A single immutable projection for the conversation, checks and comments.</summary>
public sealed class ConversationViewModel
{
    internal static string DisplayBranch(string branch) =>
        branch.StartsWith("gaia/", StringComparison.Ordinal) && Guid.TryParseExact(branch[5..], "D", out _)
            ? branch[..13]
            : branch;

    public ConversationViewModel(CodeSession? session, ConversationViewModel? prior = null)
    {
        var source = session?.History ?? [];
        var offset = Math.Max(0, source.Length - ConversationWindow.PageSize);
        var turns = source.AsSpan(offset).ToArray();
        var start = checked((session?.HistoryStart ?? 0) + offset);
        Total = session?.HistoryTotal ?? checked(start + turns.Length);
        if (start < 0 || Total < start || Total - start != turns.Length ||
            turns.Any(turn => turn == null))
            throw new InvalidDataException("Unexpected session history range.");

        // A new update on the active run should not recreate all the earlier controls
        // or close a disclosure the user is reading in an older message.
        History = prior != null && prior.Total == Total && prior.History.Length == turns.Length - 1 &&
            !prior.History.Where((item, index) => !item.Matches(turns[index])).Any()
                ? prior.History
                : turns.SkipLast(1).Select((turn, index) => new ConversationTurn(turn, start + index)).ToArray();
        Run = RunActivityViewModel.FromTurn(turns.LastOrDefault(), prior?.Run);
        Title = turns.LastOrDefault()?.Prompt ?? session?.Title ?? "";
        Clarifications = turns.LastOrDefault()?.Clarifications ?? [];
        Steering = SteeringMessage.From(session?.Steering ?? turns.LastOrDefault()?.Steering, prior?.Steering);
        Checks = new(session?.Review);
        var latest = turns.LastOrDefault()?.Summary;
        var message = session?.Message ?? "";
        var status = message.Trim().TrimEnd('.');
        bool redundant = session?.State == "review" &&
            (status.Equals(session.StateLabel, StringComparison.OrdinalIgnoreCase) ||
             status.Equals(Checks.Heading, StringComparison.OrdinalIgnoreCase));
        // A server status may repeat the review card. Never hide the actual assistant reply.
        Summary = redundant ? "" : message;
        TurnSummary = latest == Summary ? "" : latest ?? "";
        Context = session == null ? "" : $"{session.Repository} · {DisplayBranch(session.Branch)} · {session.Host}";
        Compaction = session?.Compaction switch
        {
            { State: "compacting" } => "Compacting context…",
            { State: "compacted" } done when turns.Any(turn =>
                turn.Activity?.Entries?.Any(entry => entry is { Kind: "compaction" } &&
                    !string.IsNullOrWhiteSpace(entry.Text) && entry.At == done.At) == true) => "",
            { State: "compacted" } done => $"Context automatically compacted · {done.At.ToLocalTime():t}",
            { State: "failed" } => "Context could not be compacted.",
            _ => ""
        };
        Question = OpenQuestion(session);
        Queued = session?.QueuedPrompt ?? "";
        QueuedLabel = session?.QueuedPrompt == null ? "" : $"Queued follow-up · {session.QueuedModel ?? session.Model}";
        if (session?.QueuedReasoningEffort is { Length: > 0 } effort && QueuedLabel.Length > 0)
            QueuedLabel += $" · {new ReasoningOption(effort).Label}";
        Results = Checks.Output;
        Discussion = string.Join("\n\n", (session?.Comments ?? []).OfType<CodeComment>()
            .Select(comment => $"{comment.Path} {comment.Line}\n{comment.Body}".Trim()));
    }

    public int Total { get; }
    public ConversationTurn[] History { get; }
    public RunActivityViewModel? Run { get; }
    public CodeClarification[] Clarifications { get; }
    public SteeringMessage[] Steering { get; }
    public string Title { get; }
    public string Summary { get; }
    public string TurnSummary { get; }
    public string Context { get; }
    public string Compaction { get; }
    public CodePendingQuestion? Question { get; }
    public string Queued { get; }
    public string QueuedLabel { get; }
    public string Results { get; }
    public ReviewChecks Checks { get; }
    public string Discussion { get; }

    public static CodePendingQuestion? OpenQuestion(CodeSession? session) =>
        session is { State: "running" or "review", Question: { } question } &&
        !string.IsNullOrWhiteSpace(question.Id) && !string.IsNullOrWhiteSpace(question.Text)
            ? question : null;
}
