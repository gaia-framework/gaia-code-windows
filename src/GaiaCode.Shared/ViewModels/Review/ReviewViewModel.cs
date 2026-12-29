using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record ReviewScope(string Key, string Label);

public sealed class ReviewViewModel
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

    private readonly HashSet<CodeDiffFile> displayed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> paths = new(StringComparer.Ordinal);
    private CodeReview? indexed;

    public CodeDiffFile[] Files { get; private set; } = [];
    public CodeReview? Evidence { get; private set; }
    public string? Revision => Evidence?.Revision;
    public string Totals { get; private set; } = "";
    public string Scope { get; private set; } = "branch";

    public bool CanAnnotate(CodeReview? current, CodeDiffFile file)
    {
        if (current == null || string.IsNullOrWhiteSpace(current.Revision) || current.Revision != Revision ||
            Scope is not ("branch" or "last" or "uncommitted" or "unstaged") || !displayed.Contains(file))
            return false;

        // Each file header asks this question when the diff is built or folded.
        if (!ReferenceEquals(current, indexed))
        {
            paths.Clear();
            paths.UnionWith((current.Files ?? []).OfType<CodeChange>()
                .Select(item => item.Path).Where(path => !string.IsNullOrWhiteSpace(path)));
            indexed = current;
        }
        return paths.Contains(file.Path);
    }

    public void Replace(CodeReview? review, string scope)
    {
        Scope = scope;
        Evidence = review;
        Files = CodeDiff.Parse(review);
        indexed = null;
        paths.Clear();
        displayed.Clear();
        displayed.UnionWith(Files);
        var count = Files.Length;
        Totals = (review?.Truncated is true ? "Partial · " : "") +
            $"{count} {(count == 1 ? "file" : "files")}   +{Files.Sum(file => file.Additions)}  −{Files.Sum(file => file.Deletions)}";
    }
}
