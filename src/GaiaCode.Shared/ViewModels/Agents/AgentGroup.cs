using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>A single public specialist report. Context belongs to this agent alone.</summary>
public sealed record Specialist(CodeRunAgent Agent)
{
    public string Name => Agent.Name;
    public string Assignment => Agent.Task;
    public string Summary => Agent.Summary?.Trim() ?? "";
    public bool HasSummary => Summary.Length > 0;
    public bool Active => Agent.Status is "queued" or "running";
    public string Updated => $"Updated {Agent.UpdatedAt.ToLocalTime():g}";
    public ContextUsage? Usage { get; } = ContextUsage.From(Agent.Context);
    public bool HasContext => Usage != null;
    public string Context => Usage is { } usage ? $"Context · {usage.Label} used · " +
        $"{usage.Snapshot.InputTokens:N0} / {usage.Snapshot.UsableTokens:N0} tokens" : "";

    public string Model => string.IsNullOrWhiteSpace(Agent.Team) ? Agent.Model : $"{Agent.Team} · {Agent.Model}";

    public string Status => Agent.Status switch
    {
        "running" => "Running",
        "queued" => "Queued",
        "completed" => "Completed",
        "failed" => "Failed",
        "stopped" => "Stopped",
        _ => "Unavailable"
    };

    public string Icon => Agent.Status switch
    {
        "running" => "\uE768",
        "queued" => "\uE823",
        "completed" => "\uE73E",
        "failed" => "\uE7BA",
        _ => "\uE71A"
    };
}

public sealed class AgentGroup
{
    private AgentGroup(Specialist[] members)
    {
        Members = members;
        var count = members.Length == 1 ? "1 agent" : $"{members.Length} agents";
        if (members.Length == 1)
        {
            Heading = $"{count} · {members[0].Status}";
            return;
        }

        var active = members.Count(agent => agent.Active);
        var failed = members.Count(agent => agent.Agent.Status == "failed");
        var stopped = members.Count(agent => agent.Agent.Status == "stopped");
        var state = active > 0 ? $"{active} active" : failed == 0 && stopped == 0 ? "Completed" : "Finished";
        Heading = $"{count} · {state}";
        if (failed > 0) Heading += $" · {failed} failed";
        if (stopped > 0) Heading += $" · {stopped} stopped";
    }

    public Specialist[] Members { get; }
    public string Heading { get; }

    public static AgentGroup? From(CodeRunAgent[]? agents)
    {
        if (agents is not { Length: > 0 }) return null;

        // Context updates should not reorder the sheet while someone is reading it.
        var members = agents.Where(item => item is { Status: "queued" or "running" or "completed" or "failed" or "stopped" }
                && item.UpdatedAt != default && !string.IsNullOrWhiteSpace(item.Id)
                && !string.IsNullOrWhiteSpace(item.Name) && !string.IsNullOrWhiteSpace(item.Task))
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .Select(group => new Specialist(group.MaxBy(item => item.UpdatedAt)!))
            .OrderByDescending(agent => agent.Active)
            .ToArray();

        return members.Length > 0 ? new(members) : null;
    }
}
