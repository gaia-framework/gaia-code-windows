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
    public PromptAttachments Attachments { get; } = new();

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
        var prior = Current?.Id == snapshot.Id ? Conversation : null;
        // Validate the incoming tail before publishing any part of this session.
        var conversation = new ConversationViewModel(snapshot, prior);
        UpdateSummary(snapshot);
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

    public void ClearSelection()
    {
        Attachments.Clear();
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
        Checkpoints = null,
        // A live voice draft can change without advancing the task version.
        // Only the open conversation needs the choices and individual replies.
        Question = session.Question is { } question ? question with { Options = [], Items = null } : null,
        Approval = session.Approval is { } approval ? approval with { Tools = [] } : null,
        QueuedPrompt = null,
        QueuedAttachments = null
    };
}

/// <summary>A single immutable projection for the conversation, checks and comments.</summary>
public sealed class ConversationViewModel
{
    internal static string DisplayBranch(string branch) =>
        branch.StartsWith("gaia/", StringComparison.Ordinal) && Guid.TryParseExact(branch[5..], "D", out _)
            ? branch[..13]
            : branch;

    internal static int ValidateHistory(CodeSession? session)
    {
        var source = session?.History ?? [];
        var first = session?.HistoryStart ?? 0;
        if (first < 0 || source.Length > int.MaxValue - first ||
            session?.HistoryTotal is { } total && total != first + source.Length)
            throw new InvalidDataException("Unexpected session history range.");

        foreach (var turn in source.AsSpan(Math.Max(0, source.Length - ConversationWindow.PageSize)))
            if (turn == null)
                throw new InvalidDataException("Unexpected session history range.");

        return first + source.Length;
    }

    public ConversationViewModel(CodeSession? session, ConversationViewModel? prior = null)
    {
        Total = ValidateHistory(session);
        var source = session?.History ?? [];
        var offset = Math.Max(0, source.Length - ConversationWindow.PageSize);
        var turns = source.AsSpan(offset).ToArray();

        History = ProjectHistory(turns, Total - turns.Length, prior?.History ?? []);
        Run = RunActivityViewModel.FromTurn(turns.LastOrDefault(), prior?.Run);
        Title = turns.LastOrDefault()?.Prompt ?? session?.Title ?? "";
        var files = turns.LastOrDefault()?.Attachments;
        Attachments = prior != null && (files ?? []).SequenceEqual(prior.Attachments ?? []) ? prior.Attachments : files;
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

    private static ConversationTurn[] ProjectHistory(CodeTurn[] turns, int start, ConversationTurn[] prior)
    {
        // The last turn has its own live controls. Match older rows by absolute
        // index even when a new turn slides the server's tail forward.
        if (turns.Length < 2) return [];

        var previousStart = prior.Length == 0 ? 0 : prior[0].Index;
        var rows = previousStart == start && prior.Length == turns.Length - 1
            ? prior : new ConversationTurn[turns.Length - 1];
        for (int index = 0; index < rows.Length; index++)
        {
            int previous = start + index - previousStart;
            if (previous >= 0 && previous < prior.Length && prior[previous].Matches(turns[index]))
            {
                if (rows != prior)
                    rows[index] = prior[previous];
                continue;
            }

            if (rows == prior)
                rows = prior.ToArray();
            rows[index] = new(turns[index], start + index);
        }

        return rows;
    }

    public int Total { get; }
    public ConversationTurn[] History { get; }
    public RunActivityViewModel? Run { get; }
    public CodeClarification[] Clarifications { get; }
    public SteeringMessage[] Steering { get; }
    public string Title { get; }
    public CodeAttachment[]? Attachments { get; }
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
