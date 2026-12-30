using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>One separately confirmed operation on the reviewed commit, never a sequence of automatic steps.</summary>
public sealed record PublicationAction(string Action, string Label, string Prompt, string Details)
{
    private const string Merge = "merge";

    public static PublicationAction? For(CodeCapabilities? access, CodeSession? session)
    {
        if (access == null || session == null) return null;
        var hosted = session.Github.GetValueOrDefault();

        // An older Assistant may advertise push and draft globally. A paired Code
        // client also requires a grant on the particular GitHub session.
        bool Offered(string action) => access.Allows(session, action) &&
            (!hosted || (session.GithubActions ?? []).Contains(action, StringComparer.Ordinal)) &&
            (action is not ("ready" or Merge) || PullRequestLink(session) != null);

        (string Action, string Label, string Prompt)? next = session switch
        {
            _ when Offered("push") => ("push", hosted ? "Push to GitHub" : "Push", "Push the reviewed commit?"),
            _ when Offered("draft") => ("draft", "Create draft PR", "Open a draft pull request on GitHub?"),
            _ when Offered("ready") => ("ready", "Mark ready", "Mark the draft ready for review?"),
            _ when Offered(Merge) => (Merge, "Merge PR", "Merge the pull request on GitHub?"),
            _ => null
        };
        if (next is not { } choice) return null;

        return Describe(access, session, choice, hosted);
    }

    private static PublicationAction Describe(CodeCapabilities access, CodeSession session,
        (string Action, string Label, string Prompt) choice, bool hosted)
    {
        var target = access.Targets?.FirstOrDefault(item => item.Id == session.TargetId);
        var destination = session.Destination;
        var baseBranch = session.BaseBranch ?? target?.Branch;
        var suffix = $" / {session.Branch} → {baseBranch}";
        if (hosted && target != null && destination != null && destination.EndsWith(suffix, StringComparison.Ordinal))
            destination = destination[..^suffix.Length];
        var details = $"Destination  {destination}\n";
        if (session.CommitSha != session.Review?.Revision)
            details += $"Commit  {session.CommitSha}\n";
        if (session.PullRequest is { Length: > 0 } url) details += $"Pull request  {url}\n";
        if (hosted && !string.IsNullOrWhiteSpace(baseBranch)) details += $"Base branch  {baseBranch}\n";
        if (choice.Action == Merge) details += "This will update the pull request’s base branch.\n";

        return new(choice.Action, choice.Label, choice.Prompt, $"{details}\n{session.PublicationSummary}");
    }

    /// <summary>Bind a direct composer send to the published head the user saw, independent of action grants.</summary>
    public static string? ComposerHead(CodeSession? session)
    {
        if (session is not { State: "review", Github: true })
            return null;

        return !string.IsNullOrWhiteSpace(session.CommitSha) && session.Pushed == session.CommitSha
            ? session.Pushed : null;
    }

    public static string Status(CodeSession? session)
    {
        if (session is not { Github: true }) return "";
        if (session.MergedSha is { Length: > 0 }) return "Merged on GitHub";
        if (session.PullRequest != null)
            return session.PullRequestReady.GetValueOrDefault() ? "Ready for review" : "Draft pull request";
        if (session.HasPushTarget)
            return session.Pushed == session.CommitSha ? "Pushed to GitHub" : "Committed · Not pushed";
        return session.Pushed != null ? "Earlier commit pushed to GitHub" : "";
    }

    /// <summary>Open only the canonical PR for the exact destination reported by the server.</summary>
    public static Uri? PullRequestLink(CodeSession? session)
    {
        if (session is not { Github: true, PullRequest: { } link, Destination: { } destination }) return null;
        var repo = destination.Split(" / ", 2)[0];
        return PullRequestNumber(link) is { } number && link == $"https://{repo}/pull/{number}" ? new Uri(link) : null;
    }

    // Model-provided labels must spell out the exact GitHub destination.
    // No redirects, query strings, encoded characters or alternate schemes.
    public static Uri? MarkdownPullRequest(string? url, string label)
    {
        if (url == null || PullRequestNumber(url) is not { } number) return null;
        var repository = url["https://github.com/".Length..url.LastIndexOf("/pull/", StringComparison.Ordinal)];
        return repository.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/') &&
            label == $"{repository} #{number}" ? new Uri(url) : null;
    }

    // A child summary can identify a PR, but only its own fresh session can authorize navigation.
    internal static string? PullRequestNumber(string? link)
    {
        if (link == null || !link.StartsWith("https://github.com/", StringComparison.Ordinal) ||
            !Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.AbsoluteUri != link ||
            uri.Query.Length > 0 || uri.Fragment.Length > 0 ||
            uri.Segments is not ["/", var owner, var repo, "pull/", var number]) return null;

        return owner.Length > 1 && repo.Length > 1 && number.Length > 0 &&
            number[0] != '0' && number.All(char.IsAsciiDigit) ? number : null;
    }
}
