using Gaia.Sdk.Code;

namespace GaiaCode.Models;

public sealed record FileMatch(string Path)
{
    public string Name { get; } = Path[(Path.LastIndexOf('/') + 1)..];
    public string Folder { get; } = Path.LastIndexOf('/') is var slash && slash > 0
        ? Path[..slash] : "Repository root";
}

/// <summary>Keep only the visible page and server cursor history. An old peer that ignores
/// pagination supplies a single immutable snapshot for local paging and filtering.</summary>
public sealed class FilePage
{
    public const int Size = 250;
    public string Query { get; private init; } = "";
    public string[] Files { get; private init; } = [];
    public FolderItem[] Roots { get; private init; } = [];
    public FileMatch[] Matches { get; private init; } = [];
    public int Number => previous.Length + 1;
    public bool HasNext => next != null || legacyMatches != null && Number * Size < legacyMatches.Length;
    public bool HasPrevious => previous.Length > 0;
    public string Summary
    {
        get
        {
            if (Files.Length == 0) return Query.Length == 0 ? "No editable files" : "No matching paths";
            var count = Files.Length == 1 ? "1 file" : $"{Files.Length:N0} files";
            return HasNext || HasPrevious ? $"Page {Number:N0} · {count}" : count;
        }
    }

    private string? cursor;
    private string? next;
    private string?[] previous = [];
    private string[]? legacy;
    private string[]? legacyMatches;

    public async Task<FilePage> LoadAsync(string query, int move,
        Func<string, string?, CancellationToken, Task<CodeTree>> fetch, CancellationToken token = default)
    {
        if (move is < -1 or > 1 || move != 0 && query != Query ||
            move == 1 && !HasNext || move == -1 && !HasPrevious)
            throw new ArgumentException("A page must belong to the active search.");

        string? after = move switch { 1 => next, -1 => previous[^1], _ => null };
        string?[] stack = move switch { 1 => [.. previous, cursor], -1 => previous[..^1], _ => [] };
        token.ThrowIfCancellationRequested();
        var prefiltered = move != 0 ? legacyMatches : null;
        var source = prefiltered ?? legacy;
        var result = source != null ? new CodeTree(source) :
            await fetch(query, after, token).ConfigureAwait(false);

        return await Task.Run(() => CreatePage(result, query, after, stack, prefiltered, token), token)
            .ConfigureAwait(false);
    }

    private FilePage CreatePage(CodeTree result, string query, string? after, string?[] stack, string[]? prefiltered,
        CancellationToken token)
    {
        ValidateCursor(result, after, stack);
        var snapshot = legacy;
        // Never cache a filtered result as the entire repository.
        if (query.Length == 0 && after == null && result.Next == null && result.Files.Length > Size)
            snapshot = result.Files;
        var all = snapshot ?? result.Files;
        var matches = prefiltered ?? all;
        if (prefiltered == null && result.Next == null && after == null && query.Length != 0)
            matches = all.Where(file =>
            {
                token.ThrowIfCancellationRequested();
                return file.Contains(query, StringComparison.OrdinalIgnoreCase);
            }).ToArray();
        var localPage = snapshot != null || prefiltered != null || matches.Length > Size;
        var offset = localPage ? stack.Length * Size : 0;
        var files = matches.Skip(offset).Take(Size).Distinct(StringComparer.Ordinal).ToArray();
        token.ThrowIfCancellationRequested();
        return new FilePage
        {
            Query = query,
            cursor = after,
            next = result.Next,
            previous = stack,
            legacy = snapshot,
            legacyMatches = localPage ? matches : null,
            Files = files,
            Roots = query.Length == 0 ? FolderItem.Build(files) : [],
            Matches = query.Length == 0 ? [] : files.Select(path => new FileMatch(path)).ToArray()
        };
    }

    private static void ValidateCursor(CodeTree result, string? after, string?[] stack)
    {
        if (result.Next != null && (result.Next == after || stack.Contains(result.Next) ||
            result.Files.Length > Size || result.Files.Length == 0))
            throw new InvalidDataException("Invalid repository cursor.");
    }
}
