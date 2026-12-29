using System.Text.RegularExpressions;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record DiffOptions(bool Split = false, bool Wrap = true, bool Words = true,
    bool IgnoreSpacing = false, bool HideImports = false)
{
    public bool Filtered => IgnoreSpacing || HideImports;
}

public sealed record ChangeLine(CodeDiffLine? Old, CodeDiffLine? New)
{
    public bool Replacement => Old?.Marker == "-" && New?.Marker == "+";
}

public readonly record struct ChangedSpan(int Start, int Length);

/// <summary>Presentation only. Never change the patch or coordinates used by Git actions.</summary>
public static partial class DiffPresentation
{
    public static IEnumerable<ChangeLine> Align(CodeDiffLine[] lines, DiffOptions options)
    {
        for (int index = 0; index < lines.Length;)
        {
            var line = lines[index];
            if (line.Marker is not ("+" or "-"))
            {
                if (ShowContext(line, options))
                    yield return new(line, line);
                index++;
                continue;
            }

            int start = index;
            while (index < lines.Length && lines[index].Marker == "-") index++;
            int middle = index;
            while (index < lines.Length && lines[index].Marker == "+") index++;
            foreach (var pair in AlignChanges(lines, options, start, middle, index))
                yield return pair;
        }
    }

    private static bool ShowContext(CodeDiffLine line, DiffOptions options) =>
        line.Marker != " " || !options.HideImports || !Import().IsMatch(line.Text);

    private static IEnumerable<ChangeLine> AlignChanges(CodeDiffLine[] lines, DiffOptions options,
        int start, int middle, int end)
    {
        int count = Math.Max(middle - start, end - middle);
        for (int i = 0; i < count; i++)
        {
            var left = start + i < middle ? lines[start + i] : null;
            var right = middle + i < end ? lines[middle + i] : null;
            if (options.IgnoreSpacing && Equivalent(left?.Text, right?.Text)) continue;
            if (options.HideImports)
            {
                left = WithoutImport(left);
                right = WithoutImport(right);
            }
            if (left != null || right != null) yield return new(left, right);
        }
    }

    private static CodeDiffLine? WithoutImport(CodeDiffLine? line) =>
        line != null && Import().IsMatch(line.Text) ? null : line;

    private static bool Equivalent(string? left, string? right) =>
        string.Equals(Spacing().Replace(left ?? "", ""), Spacing().Replace(right ?? "", ""), StringComparison.Ordinal);

    // Bounded token comparison keeps generated files from blocking the editor.
    public static (ChangedSpan[] Old, ChangedSpan[] New) Highlights(ChangeLine pair)
    {
        if (!pair.Replacement || pair.Old!.Text.Length > 4096 || pair.New!.Text.Length > 4096) return ([], []);
        var a = Token().Matches(pair.Old.Text);
        var b = Token().Matches(pair.New.Text);
        if (a.Count > 128 || b.Count > 128) return ([], []);

        var scores = CommonTokenScores(a, b);
        var old = new List<ChangedSpan>();
        var next = new List<ChangedSpan>();
        int x = 0, y = 0;
        while (x < a.Count || y < b.Count)
        {
            if (x < a.Count && y < b.Count && a[x].ValueSpan.SequenceEqual(b[y].ValueSpan))
            {
                x++;
                y++;
            }
            else if (y == b.Count || x < a.Count && scores[x + 1, y] >= scores[x, y + 1])
            {
                old.Add(new(a[x].Index, a[x].Length));
                x++;
            }
            else
            {
                next.Add(new(b[y].Index, b[y].Length));
                y++;
            }
        }
        return (old.ToArray(), next.ToArray());
    }

    private static byte[,] CommonTokenScores(MatchCollection a, MatchCollection b)
    {
        var scores = new byte[a.Count + 1, b.Count + 1];
        for (int i = a.Count - 1; i >= 0; i--)
            for (int j = b.Count - 1; j >= 0; j--)
                scores[i, j] = a[i].ValueSpan.SequenceEqual(b[j].ValueSpan)
                    ? (byte)(scores[i + 1, j + 1] + 1)
                    : Math.Max(scores[i + 1, j], scores[i, j + 1]);
        return scores;
    }

    [GeneratedRegex(@"^\s*(?:import\s|from\s+[\w.]+\s+import\s|using\s+(?:static\s+)?[\w.]+\s*;|#\s*include\s*[<""])")]
    private static partial Regex Import();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spacing();

    [GeneratedRegex(@"\w+|\s+|[\uD800-\uDBFF][\uDC00-\uDFFF]|[^\w\s]")]
    private static partial Regex Token();
}
