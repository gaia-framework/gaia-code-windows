using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record RunDetail(string Label, string Value);

/// <summary>Only server-supplied public entries are eligible for display. Reasoning is opt-in.</summary>
public sealed class RunActivityViewModel
{
    private readonly CodeRunActivity activity;
    private readonly CodeClarification[] replies;
    private readonly string? model;
    private readonly string? effort;

    internal RunActivityViewModel(CodeRunActivity activity, CodeTurn turn, RunActivityViewModel? prior)
    {
        this.activity = activity;
        replies = turn.Clarifications ?? [];
        model = turn.Model;
        effort = turn.ReasoningEffort;
        Context = ContextUsage.From(activity.Context);

        Agents = prior is not null && AgentGroup.SameMembers(prior.activity.Agents, activity.Agents)
            ? prior.Agents : AgentGroup.From(activity.Agents);
        if (prior is not null && prior.SameTimeline(activity, replies))
        {
            Updates = prior.Updates;
            Timeline = prior.Timeline;
            Reasoning = prior.Reasoning;
            Compactions = prior.Compactions;
            return;
        }

        var entries = (activity.Entries ?? []).Where(entry => entry != null && !string.IsNullOrWhiteSpace(entry.Text)).ToArray();
        Timeline = RunUpdate.Group(entries, prior?.Timeline ?? [], replies, activity.Omitted > 0);
        Updates = Timeline.Where(entry => !entry.IsReasoning && !entry.IsCompaction && !entry.IsClarification).ToArray();
        Reasoning = Timeline.Where(entry => entry.IsReasoning).ToArray();
        Compactions = Timeline.Where(entry => entry.IsCompaction).ToArray();
    }

    private bool SameTimeline(CodeRunActivity next, CodeClarification[] responses) =>
        (activity.Omitted > 0) == (next.Omitted > 0) &&
        replies.SequenceEqual(responses) && (activity.Entries ?? []).SequenceEqual(next.Entries ?? []);

    public static RunActivityViewModel? FromTurn(CodeTurn? turn, RunActivityViewModel? prior = null)
    {
        if (turn?.Activity is not { Id.Length: > 0, Status: "running" or "completed" or "failed" or "stopped" } snapshot)
            return null;

        if (prior?.Id != snapshot.Id)
            prior = null;

        if (prior != null && prior.model == turn.Model && prior.effort == turn.ReasoningEffort &&
            prior.activity == snapshot with { Entries = prior.activity.Entries, Agents = prior.activity.Agents } &&
            AgentGroup.SameMembers(prior.activity.Agents, snapshot.Agents) &&
            prior.SameTimeline(snapshot, turn.Clarifications ?? []))
            return prior;

        return new RunActivityViewModel(snapshot, turn, prior);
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
