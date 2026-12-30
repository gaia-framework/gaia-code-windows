using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public enum CheckOutcome { Missing, Incomplete, Failed, Passed }

/// <summary>Only the task's saved review carries test results. Comparisons and hosted CI are separate.</summary>
public sealed class ReviewChecks
{
    public ReviewChecks(CodeReview? review)
    {
        var checks = review?.Checks ?? [];
        int passed = checks.Count(check => check?.Status == "passed");
        int failed = checks.Count(check => check?.Status == "failed");
        int incomplete = checks.Length - passed - failed;
        Outcome = (failed, incomplete, passed) switch
        {
            (> 0, _, _) => CheckOutcome.Failed,
            (_, > 0, _) => CheckOutcome.Incomplete,
            (_, _, > 0) => CheckOutcome.Passed,
            _ => CheckOutcome.Missing
        };
        Heading = Outcome switch
        {
            CheckOutcome.Failed => "Workspace checks failed",
            CheckOutcome.Incomplete => "Workspace checks incomplete",
            CheckOutcome.Passed => "Workspace checks passed",
            _ => "No test results"
        };
        Revision = review?.Revision is { Length: > 0 } revision
            ? $"Revision {revision[..Math.Min(10, revision.Length)]}" : "No saved revision";
        var counts = new List<string>();
        if (failed > 0) counts.Add($"{failed} failed");
        if (incomplete > 0) counts.Add($"{incomplete} incomplete");
        if (passed > 0) counts.Add($"{passed} passed");
        Detail = string.Join(" · ", counts.Prepend(Revision));
        PartialReview = review?.Truncated is true;
        HasOutput = checks.Any(item => !string.IsNullOrWhiteSpace(item?.Output));
        Output = string.Join("\n\n", checks.OfType<CodeCheck>()
            .OrderBy(item => item.Status switch { "failed" => 0, "passed" => 2, _ => 1 })
            .Select(item => $"{item.Name} · {Status(item)}\n{(string.IsNullOrWhiteSpace(item.Output) ? "No output was saved." : item.Output)}"));
    }

    private static string Status(CodeCheck check) => check.Status is "passed" or "failed" ? check.Status : "incomplete";
    public CheckOutcome Outcome { get; }
    public string Heading { get; }
    public string Revision { get; }
    public string Detail { get; }
    public string Output { get; }
    public bool HasOutput { get; }
    public bool PartialReview { get; }

    public string Guidance(bool canRun, bool stale)
    {
        if (stale) return "These results belong to the saved review. Verify the worktree before relying on them.";
        var next = canRun ? " Rerun checks to test again." : " Running checks is unavailable here.";
        var guidance = Outcome switch
        {
            CheckOutcome.Failed => "Review the failing check and fix the issue." + next,
            CheckOutcome.Incomplete => "At least one check returned no final result." + next,
            CheckOutcome.Passed => "All saved checks passed for this revision.",
            _ => "No test result was saved for this revision." +
                (canRun ? " Choose Run checks to test it." : " Running checks is unavailable here.")
        };
        return PartialReview ? $"{guidance} The diff is incomplete, so publishing is blocked." : guidance;
    }
}
