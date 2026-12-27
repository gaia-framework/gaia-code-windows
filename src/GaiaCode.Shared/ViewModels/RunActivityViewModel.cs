using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record ConversationTurn(CodeTurn Turn, int Index = 0)
{
    public string Prompt => Turn.Prompt;
    public CodeAttachment[]? Attachments => Turn.Attachments;
    public string Summary => Turn.Summary;
    public CodeClarification[]? Clarifications => Turn.Clarifications;
    public SteeringMessage[] Steering { get; } = SteeringMessage.From(Turn.Steering);
    public RunActivityViewModel? Run { get; } = RunActivityViewModel.FromTurn(Turn);

    internal bool Matches(CodeTurn next)
    {
        if (ReferenceEquals(next, Turn)) return true;
        if (Turn.Prompt != next.Prompt || Turn.Summary != next.Summary || Turn.Model != next.Model ||
            Turn.ReasoningEffort != next.ReasoningEffort ||
            !(Turn.Attachments ?? []).SequenceEqual(next.Attachments ?? []) ||
            !(Turn.Steering ?? []).SequenceEqual(next.Steering ?? []) ||
            !(Turn.Clarifications ?? []).SequenceEqual(next.Clarifications ?? []))
            return false;

        var prior = Turn.Activity;
        var current = next.Activity;
        if (prior == null || current == null) return prior == current;
        return prior == current with { Entries = prior.Entries, Agents = prior.Agents } &&
            (prior.Agents ?? []).SequenceEqual(current.Agents ?? []) &&
            (prior.Entries ?? []).SequenceEqual(current.Entries ?? []);
    }
}

public sealed record RunDetail(string Label, string Value);

public sealed record ContextUsage(CodeRunContext Snapshot)
{
    public decimal Percent => 100m * Snapshot.InputTokens / Snapshot.UsableTokens;
    private decimal RoundedPercent => Math.Round(Percent, MidpointRounding.AwayFromZero);
    private string Rounded => RoundedPercent switch
    {
        0 when Snapshot.InputTokens > 0 => "<1%",
        100 when Snapshot.InputTokens < Snapshot.UsableTokens => ">99%",
        _ => $"{Percent:N0}%"
    };
    public string Label => Snapshot.Accuracy == "measured" ? Rounded :
        RoundedPercent is > 0 and < 100 ? $"≈{Rounded}" : $"Est. {Rounded}";
    public string Description => $"Last request · {Snapshot.Accuracy} at {Snapshot.At.ToLocalTime():G}\n" +
        $"{Label} used · {Snapshot.InputTokens:N0} of {Snapshot.UsableTokens:N0} usable tokens\n" +
        $"{Snapshot.WindowTokens:N0} total · {Snapshot.ReservedOutputTokens:N0} reserved for output";

    public static ContextUsage? From(CodeRunContext? value) =>
        value is { InputTokens: >= 0, UsableTokens: > 0, ReservedOutputTokens: >= 0, WindowTokens: > 0,
            Accuracy: "measured" or "estimated" } && value.At != default &&
            value.InputTokens <= value.UsableTokens &&
            value.UsableTokens == value.WindowTokens - value.ReservedOutputTokens ? new(value) : null;
}

/// <summary>Only server-supplied public entries are eligible for display. Reasoning is opt-in.</summary>
public sealed class RunActivityViewModel
{
    private readonly CodeRunActivity activity;
    private readonly string? model;

    private readonly string? effort;

    private RunActivityViewModel(CodeRunActivity activity, CodeTurn turn, RunActivityViewModel? prior)
    {
        this.activity = activity;
        model = turn.Model;
        effort = turn.ReasoningEffort;
        Context = ContextUsage.From(activity.Context);
        Agents = prior?.Id == Id && (prior.activity.Agents ?? []).SequenceEqual(activity.Agents ?? [])
            ? prior.Agents : AgentGroup.From(activity.Agents);
        if (prior?.Id == Id && (prior.activity.Entries ?? []).SequenceEqual(activity.Entries ?? []))
        {
            Updates = prior.Updates;
            Timeline = prior.Timeline;
            Reasoning = prior.Reasoning;
            Compactions = prior.Compactions;
            return;
        }

        var entries = (activity.Entries ?? []).Where(entry => entry != null && !string.IsNullOrWhiteSpace(entry.Text)).ToArray();
        Timeline = RunUpdate.Group(entries, prior?.Id == Id ? prior.Timeline : []);
        Updates = Timeline.Where(entry => !entry.IsReasoning && !entry.IsCompaction).ToArray();
        Reasoning = Timeline.Where(entry => entry.IsReasoning).ToArray();
        Compactions = Timeline.Where(entry => entry.IsCompaction).ToArray();
    }

    public static RunActivityViewModel? FromTurn(CodeTurn? turn, RunActivityViewModel? prior = null)
    {
        if (turn?.Activity is not { Id.Length: > 0, Status: "running" or "completed" or "failed" or "stopped" } snapshot)
            return null;

        if (prior != null && prior.model == turn.Model && prior.effort == turn.ReasoningEffort &&
            prior.activity == snapshot with { Entries = prior.activity.Entries, Agents = prior.activity.Agents } &&
            (prior.activity.Agents ?? []).SequenceEqual(snapshot.Agents ?? []) &&
            (prior.activity.Entries ?? []).SequenceEqual(snapshot.Entries ?? []))
            return prior;

        return new(snapshot, turn, prior);
    }

    public string Id => activity.Id;
    public string Status => activity.Status;
    public bool Running => Status == "running" && activity.FinishedAt == null;
    public ContextUsage? Context { get; }
    public AgentGroup? Agents { get; }
    public RunUpdate[] Timeline { get; }
    public RunUpdate[] Updates { get; }
    public RunUpdate[] Reasoning { get; }
    public RunUpdate[] Compactions { get; }
    public string Latest => Running ? Updates.LastOrDefault()?.Text ?? "" : "";
    public string Omitted => activity.Omitted switch
    {
        1 => "1 earlier update omitted",
        > 1 => $"{activity.Omitted:N0} earlier updates omitted",
        _ => ""
    };

    public string Heading(DateTimeOffset now)
    {
        var elapsed = Elapsed(now);
        return Status switch
        {
            "failed" => elapsed == null ? "Failed" : $"Failed after {elapsed}",
            "stopped" => elapsed == null ? "Stopped" : $"Stopped after {elapsed}",
            "completed" => elapsed == null ? "Completed" : $"Worked for {elapsed}",
            _ => elapsed == null ? "Working" : $"Working for {elapsed}"
        };
    }

    private string? Elapsed(DateTimeOffset now)
    {
        var end = Running ? now : activity.FinishedAt;
        if (activity.StartedAt == default || end == null || end < activity.StartedAt) return null;
        var elapsed = end.Value - activity.StartedAt;
        if (elapsed.TotalHours >= 1)
            return $"{(long)elapsed.TotalHours}h {elapsed.Minutes}m {elapsed.Seconds}s";
        if (elapsed.TotalMinutes >= 1)
            return $"{elapsed.Minutes}m {elapsed.Seconds}s";

        return $"{elapsed.Seconds}s";
    }

    public IEnumerable<RunDetail> Details(DateTimeOffset now)
    {
        static string Timestamp(DateTimeOffset value)
        {
            var local = value.ToLocalTime();
            return $"{local:G} {local:zzz}";
        }

        yield return new("Status", char.ToUpperInvariant(Status[0]) + Status[1..]);
        if (!string.IsNullOrWhiteSpace(model))
            yield return new("Model", model);
        if (!string.IsNullOrWhiteSpace(effort))
            yield return new("Reasoning effort", new ReasoningOption(effort).Label);
        if (activity.StartedAt != default)
            yield return new("Started", Timestamp(activity.StartedAt));
        if (activity.FinishedAt is { } finished)
            yield return new("Finished", Timestamp(finished));
        if (Elapsed(now) is { } elapsed)
            yield return new(Running ? "Elapsed" : "Duration", elapsed);
        if (Context != null)
            yield return new("Context", Context.Description);
        if (Agents != null)
            yield return new("Delegation", Agents.Heading);
        if (activity.InputTokens >= 0)
            yield return new("Input tokens", $"{activity.InputTokens:N0}");
        if (activity.OutputTokens >= 0)
            yield return new("Output tokens", $"{activity.OutputTokens:N0}");
        if (activity.Omitted > 0)
            yield return new("Omitted updates", $"{activity.Omitted:N0}");
        yield return new("Run ID", Id);
    }
}
