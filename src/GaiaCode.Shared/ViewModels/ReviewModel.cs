using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record ReviewScope(string Key, string Label);

public sealed class ReviewModel
{
    public static ReviewScope[] Scopes { get; } =
    [
        new("branch", "Branch"),
        new("last", "Last turn"),
        new("uncommitted", "Uncommitted"),
        new("unstaged", "Unstaged"),
        new("staged", "Staged"),
        new("committed", "Committed")
    ];

    public CodeDiffFile[] Files { get; private set; } = [];
    public CodeReview? Evidence { get; private set; }
    public string? Revision => Evidence?.Revision;
    public string Totals { get; private set; } = "";
    public string Scope { get; private set; } = "branch";

    public void Replace(CodeReview? review, string scope)
    {
        Scope = scope;
        Evidence = review;
        Files = CodeDiff.Parse(review);
        var count = Files.Length;
        Totals = (review?.Truncated == true ? "Partial · " : "") +
            $"{count} {(count == 1 ? "file" : "files")}   +{Files.Sum(file => file.Additions)}  −{Files.Sum(file => file.Deletions)}";
    }
}
