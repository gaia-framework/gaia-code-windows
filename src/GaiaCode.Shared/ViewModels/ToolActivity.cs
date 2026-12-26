using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Text.Json;

namespace GaiaCode.ViewModels;

/// <summary>A contiguous stretch of tools, or an individual message from the run.</summary>
public sealed partial class RunUpdate(string kind, string text, DateTimeOffset at) : ObservableObject
{
    public string Kind => kind;
    public string Text => text;
    public string Time => at.ToLocalTime().ToString("T");
    public string Label => Kind switch
    {
        "tool" => "Tool",
        "reasoning" => "Reasoning summary",
        "compaction" => "Context compaction",
        _ => "Progress"
    };
    public int Sequence { get; init; }
    public bool IsReasoning => Kind == "reasoning";
    public int SummaryCount { get; init; }
    public bool HasIndividualDisclosure => SummaryCount > 1;
    public bool ShowSummary => IsReasoning && (HasIndividualDisclosure || ReasoningExpanded);
    public bool SingleSummary => IsReasoning && !HasIndividualDisclosure;
    public string SummaryTitle => HasIndividualDisclosure ? $"Reasoning summary {Sequence} of {SummaryCount}" : "Reasoning summary";
    public string SummaryAction => $"{(ReasoningExpanded ? "Hide" : "Show")} reasoning summary {Sequence} of {SummaryCount}";
    public string SummaryStatus => ReasoningExpanded ? "Expanded" : "Collapsed";
    public bool IsCompaction => Kind == "compaction";
    public bool IsUpdate => IsMessage && !IsReasoning && !IsCompaction;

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
    public string Status => Running ? (Failed ? "Running · Failed step" : "Running") :
        Failed ? "Failed" : Stopped ? "Stopped" : "Completed";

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

    public static RunUpdate[] Group(CodeRunEntry[] entries, RunUpdate[] previous)
    {
        var result = new List<RunUpdate>();
        var summaries = previous.Where(step => step.IsReasoning).ToArray();
        int summaryCount = entries.Count(entry => entry.Kind == "reasoning");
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
                if (first.Kind is "progress" or "tool" or "compaction")
                    result.Add(new(first.Kind, first.Text, first.At));
                if (first.Kind == "reasoning")
                {
                    var prior = summaries.ElementAtOrDefault(sequence++);
                    result.Add(new(first.Kind, first.Text, first.At)
                    {
                        Sequence = sequence,
                        SummaryCount = summaryCount,
                        ReasoningExpanded = prior?.ReasoningExpanded == true && prior.Text == first.Text &&
                            prior.Timestamp == first.At
                    });
                }
                continue;
            }

            var tools = new List<ToolActivity>();
            Add(first);
            while (i < entries.Length && Structured(entries[i])) Add(entries[i++]);
            var group = new RunUpdate("tool", Describe(tools), first.At) { Tools = [.. tools] };
            if (!group.IsGroup || tools.Any(row => open.Contains(row) || row.Entry.Id is { } id && openIds.Contains(id)))
                group.Toggle();
            result.Add(group);

            void Add(CodeRunEntry entry) => tools.Add(old[entry].FirstOrDefault() ?? new(entry));
        }

        // An operation can disappear during a refresh. Stop its pending capture and
        // release any rendered diff even if the containing run is still active.
        var retained = result.SelectMany(step => step.Tools).ToHashSet();
        foreach (var row in open)
            if (!retained.Contains(row))
                row.Close();

        return [.. result];
    }

    private static bool Structured(CodeRunEntry entry) => entry is
    {
        Kind: "tool",
        Operation: "read" or "list" or "edit" or "create" or "check" or "diff" or "debug" or "report" or "verify",
        State: "running" or "completed" or "failed" or "stopped"
    };

    private DateTimeOffset Timestamp => at;

    private static string Describe(List<ToolActivity> tools)
    {
        var phrases = tools.GroupBy(row => (Operation: row.Entry.Operation == "create" ? "edit" : row.Entry.Operation,
            row.Entry.State)).Select(group =>
        {
            var (verb, working, noun) = group.Key.Operation switch
            {
                "read" => ("read", "reading", "file"),
                "list" => ("listed", "listing", "folder"),
                "edit" => ("edited", "editing", "file"),
                "check" => ("ran", "running", "command"),
                "debug" => ("ran", "running", "debug step"),
                "diff" => ("reviewed", "reviewing", "diff"),
                "report" => ("prepared", "preparing", "report"),
                _ => ("ran", "running", "verification")
            };
            var count = group.Key.Operation is "read" or "edit" or "list"
                ? group.DistinctBy(row => row.Entry.Path ?? row.Entry.Id ?? row.Entry.Text).Count()
                : group.Count();
            var action = group.Key.State == "running" ? working : verb;
            if (group.Key.State is "failed" or "stopped")
            {
                if (group.Key.Operation == "edit") noun = "edit";
                if (group.Key.Operation == "read") noun = "read";
                return $"{count} {noun}{(count == 1 ? "" : "s")} {group.Key.State}";
            }
            return count == 1 ? $"{action} a {noun}" : $"{action} {count} {noun}s";
        });
        var text = string.Join(", ", phrases);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }
}

public sealed record ToolCapture(CodeDiffFile[] Files, string? Output, string Notice, string? Patch = null);

/// <summary>Only expanded rows hold read-only, in-memory captures.</summary>
public sealed partial class ToolActivity(CodeRunEntry entry) : ObservableObject
{
    private CancellationTokenSource? pending;
    public CodeRunEntry Entry => entry;
    public bool Running => entry.State == "running";
    public bool Failed => entry.State == "failed";
    public bool Completed => entry.State == "completed";
    public bool ShowState => !Completed && !Failed;
    public bool HasCommand => !string.IsNullOrWhiteSpace(entry.Command);
    public bool CanExpand => entry.HasDetail == true && Guid.TryParseExact(entry.Id, "D", out _);
    public bool HasPath => !string.IsNullOrWhiteSpace(entry.Path) && entry.Operation is "read" or "edit" or "create"
        && entry.Path.IndexOfAny(['\\', ':']) < 0 && !entry.Path.Any(char.IsControl)
        && entry.Path.Split('/').All(part => part is not ("" or "." or ".."));
    public string Label => HasCommand ? entry.Command! : HasPath ? entry.Path!.Split('/')[^1] : entry.Text;
    public string AccessibleLabel => $"{Label} · {Status} {Added} {Removed}";
    public bool HasLabel => !HasCommand;
    public string Info => $"{entry.Path ?? entry.Text}\n{Status} · {entry.At.ToLocalTime():T}";
    public string Status => entry.State switch
    {
        "running" => "Running",
        "failed" => "Failed",
        "stopped" => "Stopped",
        _ => "Completed"
    };
    public string Added => entry.Additions >= 0 ? $"+{entry.Additions:N0}" : "";
    public string Removed => entry.Deletions >= 0 ? $"−{entry.Deletions:N0}" : "";
    public string Icon => entry.Operation switch
    {
        "read" => "\uE8A5",
        "list" => "\uE8B7",
        "edit" or "create" => "\uE70F",
        "check" => "\uE756",
        _ => "\uE946"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chevron))]
    public partial ToolCapture? Capture { get; private set; }

    public string Chevron => Capture == null ? "\uE76C" : "\uE70D";

    public void Close()
    {
        pending?.Cancel();
        pending = null;
        Capture = null;
    }

    public async Task ToggleAsync(Func<CodeRunEntry, CancellationToken, Task<CodeRunDetail>> fetch)
    {
        if (!CanExpand || Capture != null)
        {
            Close();
            return;
        }

        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        pending = request;
        Capture = new([], null, "Loading…");
        try
        {
            var detail = await fetch(entry, request.Token);
            if (pending != request) return;
            // jsdiff's unified patch starts with a separator before the ---/+++ headers.
            // Leave all hunk contents untouched, including separator text inside the file.
            var patch = detail.Patch;
            if (patch?.StartsWith("===================================================================\n--- ", StringComparison.Ordinal) == true ||
                patch?.StartsWith("===================================================================\r\n--- ", StringComparison.Ordinal) == true)
                patch = patch[(patch.IndexOf('\n') + 1)..];
            var files = string.IsNullOrWhiteSpace(patch) ? [] :
                CodeDiff.Parse(new("", patch, detail.Truncated, null,
                    HasPath ? [new(entry.Path!, entry.Operation == "create" ? "A" : "M")] : null));
            var notice = detail.Truncated ? "Only part of this capture is available." :
                files.Length == 0 && string.IsNullOrEmpty(detail.Output) ? "No output captured." : "";
            Capture = new(files, detail.Output, notice, detail.Truncated ? null : patch);
        }
        catch (Exception error) when (error is HttpRequestException or GaiaApiException or OperationCanceledException
            or ObjectDisposedException or JsonException or InvalidDataException or ArgumentException)
        {
            if (pending == request)
                Capture = new([], null, "Details unavailable. Close and reopen this step to try again.");
        }
        finally
        {
            if (pending == request) pending = null;
        }
    }
}
