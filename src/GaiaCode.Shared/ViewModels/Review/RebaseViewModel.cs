using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Choices are scoped to a single immutable head, original base and source tip.</summary>
public sealed class RebaseViewModel(CodeRebasePreview initial)
{
    private readonly Dictionary<string, CodeRebaseChoice> selections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CodeRebaseConflict> resolved = new(StringComparer.Ordinal);

    public CodeRebasePreview Preview { get; private set; } = initial;

    public CodeRebaseChoice[] Choices { get; private set; } = [];

    // Rebuild command payloads from validated selections, independent of the displayed array.
    public CodeRebaseChoice[] CollectChoices() => selections.Values.ToArray();

    public bool Complete => Preview.Conflicts.All(conflict => selections.ContainsKey(conflict.Id));

    public string Summary => $"{Preview.Commits} {(Preview.Commits == 1 ? "commit" : "commits")} to replay";

    public string Describe(CodeRebaseChoice choice)
    {
        var conflict = resolved[choice.Id];
        var side = choice.Side == "task" ? "Replayed commit" : "Upstream so far";
        return $"{side}  ·  {conflict.Kind}\n{string.Join("\n", conflict.Paths)}";
    }

    public void Choose(string id, string side)
    {
        var conflict = Preview.Conflicts.SingleOrDefault(item => item.Id == id);
        if (conflict == null || side is not ("task" or "target"))
            throw new ArgumentException("Choose a side for a current conflict.");

        selections[id] = new(id, side);
        resolved[id] = conflict;
        Choices = CollectChoices();
    }

    public void Advance(CodeRebasePreview next)
    {
        if (Preview.Ready || !Complete || next.Head != Preview.Head || next.Target != Preview.Target ||
            next.Base != Preview.Base || next.Commits != Preview.Commits ||
            next.Conflicts.Any(conflict => selections.ContainsKey(conflict.Id)))
            throw new InvalidDataException("The rebase changed. Start again with a fresh preview.");

        Preview = next;
    }
}
