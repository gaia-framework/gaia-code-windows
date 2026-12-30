using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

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
                    !string.IsNullOrWhiteSpace(entry.Text) && entry.At == done.At) is true) => "",
            { State: "compacted" } done => $"Context automatically compacted · {done.At.ToLocalTime():t}",
            { State: "failed" } => "Context could not be compacted.",
            _ => ""
        };
        Question = OpenQuestion(session);
        PendingActivity = DescribePendingActivity(session);
        Queued = session?.QueuedPrompt ?? "";
        QueuedLabel = session?.QueuedPrompt == null ? "" : $"Queued follow-up · {session.QueuedModel ?? session.Model}";
        if (session?.QueuedReasoningEffort is { Length: > 0 } effort && QueuedLabel.Length > 0)
            QueuedLabel += $" · {new ReasoningOption(effort).Label}";
        Results = Checks.Output;
        Discussion = string.Join("\n\n", (session?.Comments ?? []).OfType<CodeComment>()
            .Select(comment => $"{comment.Path} {comment.Line}\n{comment.Body}".Trim()));
    }

    private string DescribePendingActivity(CodeSession? session)
    {
        if (Run != null || Question != null || session?.Approval != null ||
            !string.IsNullOrWhiteSpace(Summary) || !string.IsNullOrWhiteSpace(TurnSummary) ||
            session?.Compaction?.State == "compacting")
            return "";

        return session?.State switch
        {
            "queued" => "Waiting to start…",
            "running" => "Working…",
            _ => ""
        };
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
    public string PendingActivity { get; }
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
