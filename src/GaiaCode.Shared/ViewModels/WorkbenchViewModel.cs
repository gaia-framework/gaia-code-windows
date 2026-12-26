using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Owns the selected session and its lightweight navigation index.</summary>
public sealed partial class WorkbenchViewModel : ObservableObject
{
    public Navigator Navigator { get; } = new();
    public ReviewModel Review { get; } = new();
    public CodeModelChoice ModelChoice { get; } = new();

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
        Current = snapshot;
        Conversation = new(snapshot);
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

    public ConversationViewModel(CodeSession? session)
    {
        var turns = (session?.History ?? []).OfType<CodeTurn>().ToArray();
        History = turns.SkipLast(1).ToArray();
        Title = turns.LastOrDefault()?.Prompt ?? session?.Title ?? "";
        Clarifications = turns.LastOrDefault()?.Clarifications ?? [];
        Summary = session?.Message ?? "";
        var latest = turns.LastOrDefault()?.Summary;
        TurnSummary = latest == Summary ? "" : latest ?? "";
        Context = session == null ? "" :
            $"{session.Repository}   ·   {DisplayBranch(session.Branch)}   ·   {session.Host}   ·   {session.Model}   ·   {session.StateLabel}";
        Compaction = session?.Compaction switch
        {
            { State: "compacting" } => "Compacting context…",
            { State: "compacted" } done => $"Context automatically compacted · {done.At.ToLocalTime():t}",
            { State: "failed" } => "Context could not be compacted.",
            _ => ""
        };
        Question = OpenQuestion(session);
        Queued = session?.QueuedPrompt == null ? "" : $"Queued · {session.QueuedModel ?? session.Model}\n{session.QueuedPrompt}";
        Checks = new(session?.Review);
        Results = Checks.Output;
        Discussion = string.Join("\n\n", (session?.Comments ?? []).OfType<CodeComment>()
            .Select(comment => $"{comment.Path} {comment.Line}\n{comment.Body}".Trim()));
    }

    public CodeTurn[] History { get; }
    public CodeClarification[] Clarifications { get; }
    public string Title { get; }
    public string Summary { get; }
    public string TurnSummary { get; }
    public string Context { get; }
    public string Compaction { get; }
    public CodePendingQuestion? Question { get; }
    public string Queued { get; }
    public string Results { get; }
    public ReviewChecks Checks { get; }
    public string Discussion { get; }

    public static CodePendingQuestion? OpenQuestion(CodeSession? session) =>
        session is { State: "running" or "review", Question: { } question } &&
        !string.IsNullOrWhiteSpace(question.Id) && !string.IsNullOrWhiteSpace(question.Text)
            ? question : null;
}
