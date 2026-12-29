namespace GaiaCode.Models;

public sealed record FolderItem(string Text, string? Path, FolderItem[] Children)
{
    public override string ToString() => Text;

    public static FolderItem[] Build(IEnumerable<string> paths)
    {
        var root = new DirectoryNode();
        foreach (var path in paths)
        {
            var pieces = path.Split('/');
            if (pieces.Length > 100 || pieces.Any(piece => piece is "." or ".." or "")) continue;
            var current = root;
            foreach (var segment in pieces[..^1])
            {
                if (!current.Folders.TryGetValue(segment, out var child))
                {
                    child = new DirectoryNode();
                    current.Folders.Add(segment, child);
                }
                current = child;
            }

            current.Files[pieces[^1]] = path;
        }

        return root.Flatten();
    }

    private sealed class DirectoryNode
    {
        public SortedDictionary<string, DirectoryNode> Folders { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

        public FolderItem[] Flatten() => [.. Folders.Select(pair => new FolderItem(pair.Key, null, pair.Value.Flatten())),
            .. Files.Select(pair => new FolderItem(pair.Key, pair.Value, []))];
    }
}
