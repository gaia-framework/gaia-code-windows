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

    public bool Isolated => Agent.Workspace == "isolated";

    public AgentFile[] Files { get; } = (Agent.Changes ?? [])
        .Where(file => file is { Additions: >= 0, Deletions: >= 0 } && !string.IsNullOrWhiteSpace(file.Path))
        .Select(file => new AgentFile(file)).ToArray();

    public string FileCount => Files.Length == 1 ? "1 changed file" : $"{Files.Length:N0} changed files";

    public string AgentMetadata
    {
        get
        {
            if (Files.Length == 0) return Model;
            var count = Files.Length == 1 ? "1 file" : $"{Files.Length:N0} files";
            long added = 0, removed = 0;
            foreach (var change in Files.Select(file => file.Change))
            {
                added += change.Additions;
                removed += change.Deletions;
            }
            return $"{Model} · {count} +{added:N0} −{removed:N0}";
        }
    }

    public string Workspace => Agent.Integration switch
    {
        _ when Agent.Workspace == "shared" => "Shared workspace",
        "applied" => "Imported by the lead",
        "conflict" => "Import conflict",
        "discarded" => "Changes discarded",
        "pending" => "Awaiting import",
        _ when Isolated => "Isolated workspace",
        _ => ""
    };

    public string WorkspaceDescription => Agent.Workspace == "shared"
        ? "This agent edits the task files directly, subject to revision checks and tool approvals."
        : ImportDescription;

    private string ImportDescription => Agent.Integration switch
    {
        "applied" => "The lead imported these changes into the task checkout.",
        "conflict" => "The changes conflict with the task checkout. The lead needs to review them.",
        "discarded" => "The lead discarded this specialist’s changes.",
        "pending" => "Changes are isolated until the lead imports them.",
        _ => Isolated ? "This agent works in an isolated workspace." : ""
    };

    public string DisplayStatus => Workspace.Length == 0 ? Status : $"{Status} · {Workspace}";
    public string AccessibleName => $"Open {Name}, {DisplayStatus}. {Assignment} {AgentMetadata}";

    public string Icon => Agent.Status switch
    {
        "running" => "\uE768",
        "queued" => "\uE823",
        "completed" => "\uE73E",
        "failed" => "\uE7BA",
        _ => "\uE71A"
    };
}

public sealed record AgentFile(CodeAgentChange Change)
{
    public string Path => Change.Path;
    public string Added => $"+{Change.Additions:N0}";
    public string Deleted => $"−{Change.Deletions:N0}";
}

public sealed class AgentGroup
{
    internal AgentGroup(Specialist[] members)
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
        var state = active switch
        {
            > 0 => $"{active} active",
            _ when failed == 0 && stopped == 0 => "Completed",
            _ => "Finished"
        };
        Heading = $"{count} · {state}";
        if (failed > 0) Heading += $" · {failed} failed";
        if (stopped > 0) Heading += $" · {stopped} stopped";
    }

    public Specialist[] Members { get; }
    public string Heading { get; }

    // Network refreshes create new arrays even when the change counts are identical.
    public static bool SameAgent(CodeRunAgent? first, CodeRunAgent? other)
    {
        if (ReferenceEquals(first, other)) return true;
        return first != null && other != null && first == other with { Changes = first.Changes } &&
            (first.Changes ?? []).SequenceEqual(other.Changes ?? []);
    }

    public static bool SameMembers(CodeRunAgent[]? first, CodeRunAgent[]? other)
    {
        if (ReferenceEquals(first, other)) return true;
        if ((first?.Length ?? 0) != (other?.Length ?? 0)) return false;
        for (int index = 0; index < (first?.Length ?? 0); index++)
            if (!SameAgent(first![index], other![index])) return false;
        return true;
    }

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

        return members.Length > 0 ? new AgentGroup(members) : null;
    }
}
