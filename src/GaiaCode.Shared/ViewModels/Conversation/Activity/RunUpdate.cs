using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>A contiguous stretch of tools, or an individual message from the run.</summary>
public sealed partial class RunUpdate(string kind, string text, DateTimeOffset at) : ObservableObject
{
    private const string RunningState = "running";
    private const string ReasoningKind = "reasoning";
    private const string ClarificationKind = "clarification";
    public string Kind => kind;
    public string Text => text;
    public string Time => at == default ? "" : at.ToLocalTime().ToString("T");
    public string Label => Kind switch
    {
        "tool" => "Tool",
        ReasoningKind => "Reasoning summary",
        ClarificationKind => "Question",
        "compaction" => "Context compaction",
        _ => "Progress"
    };
    public int Sequence { get; init; }
    public bool IsReasoning => Kind == ReasoningKind;
    public int SummaryCount { get; init; }
    public bool HasIndividualDisclosure => SummaryCount > 1;
    public bool ShowSummary => IsReasoning && (HasIndividualDisclosure || ReasoningExpanded);
    public bool SingleSummary => IsReasoning && !HasIndividualDisclosure;
    public string SummaryTitle => HasIndividualDisclosure ? $"Reasoning summary {Sequence} of {SummaryCount}" : "Reasoning summary";
    public string SummaryAction => $"{(ReasoningExpanded ? "Hide" : "Show")} reasoning summary {Sequence} of {SummaryCount}";
    public string SummaryStatus => ReasoningExpanded ? "Expanded" : "Collapsed";
    public bool IsCompaction => Kind == "compaction";
    public bool IsClarification => Kind == ClarificationKind;
    public string? Response { get; private init; }
    public bool IsUpdate => IsMessage && !IsReasoning && !IsCompaction && !IsClarification;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSummary))]
    [NotifyPropertyChangedFor(nameof(SummaryChevron))]
    [NotifyPropertyChangedFor(nameof(SummaryAction))]
    [NotifyPropertyChangedFor(nameof(SummaryStatus))]
    public partial bool ReasoningExpanded { get; set; }

    public string SummaryChevron => ReasoningExpanded ? "\uE70D" : "\uE76C";

    public ToolActivity[] Tools { get; init; } = [];
    public bool IsGroup => Tools.Length > 1;
    public bool IsMessage => Tools.Length == 0;
    public bool Failed => Tools.Any(row => row.Failed);
    public bool Running => Tools.Any(row => row.Running);
    public bool Stopped => Tools.Any(row => row.Entry.State == "stopped");
    public bool NeedsAttention => Failed || Stopped;
    public string Status => (Running, Failed) switch
    {
        (true, true) => "Running · Failed step",
        (true, false) => "Running",
        (false, true) => "Failed",
        _ when Stopped => "Stopped",
        _ => "Completed"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chevron))]
    [NotifyPropertyChangedFor(nameof(HasVisibleTools))]
    public partial ToolActivity[]? VisibleTools { get; private set; }

    public bool HasVisibleTools => VisibleTools != null;

    public string Chevron => VisibleTools == null ? "\uE76C" : "\uE70D";

    public void Toggle()
    {
        if (VisibleTools == null) VisibleTools = Tools;
        else
        {
            foreach (var row in Tools) row.Close();
            VisibleTools = null;
        }
    }

    internal static RunUpdate[] Group(CodeRunEntry[] entries, RunUpdate[] previous,
        CodeClarification[] replies, bool omitted)
    {
        var result = new List<RunUpdate>();
        var questions = replies.Length == 0 ? null : new ResolvedQuestions(replies);
        var summaries = previous.Where(step => step.IsReasoning).ToArray();
        int summaryCount = entries.Count(entry => entry.Kind == ReasoningKind);
        int sequence = 0;
        var old = previous.SelectMany(step => step.Tools).ToLookup(row => row.Entry);
        var open = previous.Where(step => step.VisibleTools != null)
            .SelectMany(step => step.Tools.Where(row => step.IsGroup || row.Capture != null)).ToHashSet();
        var openIds = open.Select(row => row.Entry.Id).OfType<string>().ToHashSet();

        for (var i = 0; i < entries.Length;)
        {
            var first = entries[i++];
            if (!Structured(first))
            {
                switch (first.Kind)
                {
                    case ReasoningKind:
                        var prior = summaries.ElementAtOrDefault(sequence++);
                        result.Add(Summary(first, prior, sequence, summaryCount));
                        break;
                    case ClarificationKind:
                        questions?.AddMarker(result, first);
                        break;
                    case "progress" or "tool" or "compaction":
                        result.Add(new(first.Kind, first.Text, first.At));
                        break;
                    default:
                        // Ignore unknown event kinds from newer servers.
                        break;
                }
                continue;
            }

            var tools = new List<ToolActivity>();
            Add(first);
            while (i < entries.Length && Structured(entries[i])) Add(entries[i++]);
            var group = new RunUpdate("tool", Describe(tools), first.At) { Tools = [.. tools] };
            if (group.ShouldOpen(open, openIds))
                group.Toggle();
            result.Add(group);

            void Add(CodeRunEntry entry) => tools.Add(old[entry].FirstOrDefault() ?? new(entry));
        }

        ReleaseRemovedTools(result, open);
        questions?.AddUnmarked(result, omitted);
        return [.. result];
    }

    private static void ReleaseRemovedTools(List<RunUpdate> result, HashSet<ToolActivity> open)
    {
        // An operation can disappear during a refresh. Stop its pending capture and
        // release any rendered diff even if the containing run is still active.
        var retained = result.SelectMany(step => step.Tools).ToHashSet();
        foreach (var row in open.Where(row => !retained.Contains(row)))
            row.Close();
    }

    private bool ShouldOpen(HashSet<ToolActivity> open, HashSet<string> openIds) =>
        !IsGroup || Tools.Any(row => open.Contains(row) || row.Entry.Id is { } id && openIds.Contains(id));

    private static RunUpdate Summary(CodeRunEntry first, RunUpdate? prior, int sequence, int count) =>
        new(first.Kind, first.Text, first.At)
        {
            Sequence = sequence,
            SummaryCount = count,
            ReasoningExpanded = prior?.ReasoningExpanded == true && prior.Text == first.Text && prior.Timestamp == first.At
        };

    private static bool Structured(CodeRunEntry entry) => entry is
    {
        Kind: "tool",
        Operation: "read" or "list" or "edit" or "create" or "check" or "diff" or "debug" or "report" or "verify",
        State: RunningState or "completed" or "failed" or "stopped"
    };

    private DateTimeOffset Timestamp => at;

    private static string Describe(List<ToolActivity> tools)
    {
        var phrases = tools.GroupBy(row => (Operation: row.Entry.Operation == "create" ? "edit" : row.Entry.Operation,
            row.Entry.State)).Select(DescribeGroup);
        var text = string.Join(", ", phrases);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string DescribeGroup(IGrouping<(string? Operation, string? State), ToolActivity> group)
    {
        var (verb, working, noun) = group.Key.Operation switch
        {
            "read" => ("read", "reading", "file"),
            "list" => ("listed", "listing", "folder"),
            "edit" => ("edited", "editing", "file"),
            "check" => ("ran", RunningState, "command"),
            "debug" => ("ran", RunningState, "debug step"),
            "diff" => ("reviewed", "reviewing", "diff"),
            "report" => ("prepared", "preparing", "report"),
            _ => ("ran", RunningState, "verification")
        };
        var count = group.Key.Operation is "read" or "edit" or "list"
            ? group.DistinctBy(row => row.Entry.Path ?? row.Entry.Id ?? row.Entry.Text).Count()
            : group.Count();
        var action = group.Key.State == RunningState ? working : verb;
        if (group.Key.State is "failed" or "stopped")
        {
            if (group.Key.Operation == "edit") noun = "edit";
            if (group.Key.Operation == "read") noun = "read";
            return $"{count} {noun}{(count == 1 ? "" : "s")} {group.Key.State}";
        }
        return count == 1 ? $"{action} a {noun}" : $"{action} {count} {noun}s";
    }
}
