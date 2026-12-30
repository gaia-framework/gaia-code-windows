using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Automatic child sessions of the selected task. Manual task comparisons are independent.</summary>
public sealed class RelatedRepositories
{
    public RelatedRepositories(CodeSession? parent, bool stale = false)
    {
        if (parent?.RelatedTasks is not { Length: > 0 and <= 16 } children) return;
        var linked = children.Where(task => IsVisible(task, parent.Id))
            .DistinctBy(task => task.Id, StringComparer.Ordinal)
            .Select(task => new RelatedRepositoryRow(task)).ToArray();
        if (linked.Length == 0) return;
        var primary = new CodeRelatedTask(parent.Id, parent.TargetId ?? "", parent.Repository, parent.Host, parent.Branch,
            parent.Version, parent.State, parent.Question != null || parent.Approval != null, parent.Review?.Revision,
            parent.Review?.Files?.Length, parent.Review?.Checks?.Select(check => check.Status).ToArray(),
            parent.Review?.Truncated, PublicationAction.PullRequestLink(parent)?.AbsoluteUri, parent.PullRequestReady, parent.MergedSha);
        Stale = stale;
        Rows = [new(primary, true, stale), .. linked];
        var attention = Rows.Count(row => row.NeedsAttention);
        var active = Rows.Count(row => row.Active);
        var pulls = Rows.Count(row => row.HasPullRequest);
        var counts = new List<string>();
        if (attention > 0) counts.Add(attention == 1 ? "1 needs attention" : $"{attention} need attention");
        if (active > 0) counts.Add($"{active} active");
        if (pulls > 0) counts.Add(pulls == 1 ? "1 pull request" : $"{pulls} pull requests");
        Progress = string.Join(" · ", counts);
    }

    public RelatedRepositoryRow[] Rows { get; } = [];
    public bool Stale { get; }
    public bool Visible => Rows.Length > 0;
    public string Title => $"{Rows.Length} repositories";
    public bool Searchable => Rows.Length > 5;
    public string Progress { get; } = "";
    public bool HasProgress => Progress.Length > 0;

    public RelatedRepositoryRow[] Find(string query)
    {
        if (!Searchable || string.IsNullOrWhiteSpace(query)) return Rows;
        var term = query.Trim();
        return Rows.Where(row => row.OpenLabel.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            row.PullRequestTitle.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private static bool IsVisible(CodeRelatedTask? task, string parentId) =>
        task is { Version: > 0 } && !string.IsNullOrWhiteSpace(task.Repository) &&
        !string.IsNullOrWhiteSpace(task.TargetId) && !string.IsNullOrWhiteSpace(task.Id) &&
        task.Id != parentId && task.Id is not ("." or "..") && task.Id.IndexOfAny(['/', '\\']) < 0;
}

public sealed class RelatedRepositoryRow(CodeRelatedTask task, bool primary = false, bool stale = false)
{
    public bool IsCurrent => primary;
    public bool HasChecks => task.Checks?.Length > 0;
    public string Id => task.Id;
    public string Repository => task.Repository;
    public string Location => $"{task.Host} · {task.Branch}";
    public bool Active => task.State is "running" or "queued" or "stopping";
    public bool NeedsAttention => stale || task.NeedsInput || task.State is "failed" or "blocked" ||
        FailedChecks || task.Truncated is true || IncompleteChecks;
    private bool FailedChecks => task.Checks?.Contains("failed") is true;
    private bool IncompleteChecks => task.State == "review" && task.Checks?.Any(check => check is not ("passed" or "failed")) is true;
    public string Status => task.State switch
    {
        _ when stale => "Verify worktree",
        _ when task.NeedsInput => "Needs you",
        _ when FailedChecks => "Checks failed",
        _ when IncompleteChecks => "Checks incomplete",
        "review" => "Completed",
        _ => task.StateLabel
    };
    public string OpenLabel => $"{(IsCurrent ? "Current repository" : "Open repository")} · {Repository} · {Location} · {Summary}";
    public string Summary => Status + (task.ChangedFiles switch
    {
        _ when task.Truncated is true => " · Incomplete diff",
        1 => " · 1 changed file",
        >= 0 => $" · {task.ChangedFiles} changed files",
        _ => ""
    }) + (!stale && task.State == "review" && HasChecks && !FailedChecks && !IncompleteChecks ? " · Checks passed" : "");
    public string PullRequestTitle { get; } = PublicationAction.PullRequestNumber(task.PullRequest) is { } number
        ? "PR #" + number + " · " + (task.MergedSha is { Length: > 0 } ? "Merged" :
              task.PullRequestReady is true ? "Ready for review" : "Draft") : "";
    public bool HasPullRequest => PullRequestTitle.Length > 0;
    public string PullRequestLabel => $"Open {Repository} {PullRequestTitle} on GitHub";
    public string ChecksLabel => $"View checks for {Repository}";

    public Uri? VerifiedLink(CodeSession fresh) =>
        fresh.Id == task.Id && fresh.TargetId == task.TargetId && fresh.Version >= task.Version &&
        fresh.PullRequest == task.PullRequest ? PublicationAction.PullRequestLink(fresh) : null;
}
