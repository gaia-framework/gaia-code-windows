using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record SessionRow(CodeSession Session, bool Pinned, string? Project)
{
    public string Heading { get; init; } = "";
    public bool StartsGroup => Heading.Length > 0;
    public string Repository => Session.Repository;
    public string Title => Session.Title;
    public string Branch => Session.Branch;
    public string Label => $"{Repository} · {Session.Host}";
    public string Status => $"{Session.StateLabel}  ·  {Session.UpdatedAt.ToLocalTime():MMM d, h:mm tt}";
}

public sealed record ProjectChoice(string? Id, string Title, bool Pinned = false)
{
    public string Caption => Pinned ? $"📌  {Title}" : Title;
}

public sealed class Navigator
{
    private readonly Dictionary<string, CodeAssignment> assignments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> projects = new(StringComparer.Ordinal);

    public CodeProjects? Projects { get; private set; }

    public ProjectChoice[] Choices => [new(null, "All sessions"), new("", "Pinned"), .. (Projects?.Projects ?? [])
        .OrderByDescending(item => item.Pinned)
        .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(item => new ProjectChoice(item.Id, item.Name, item.Pinned))];

    public void Load(CodeProjects? value)
    {
        Projects = value;
        assignments.Clear();
        projects.Clear();
        if (value == null) return;
        foreach (var item in value.Items) assignments[item.SessionId] = item;
        foreach (var project in value.Projects) projects[project.Id] = project.Name;
    }

    public CodeAssignment? Find(string? sessionId)
        => sessionId == null ? null : assignments.GetValueOrDefault(sessionId);

    public bool IsArchived(CodeSession item) => Find(item.Id)?.ArchivedVersion == item.Version;

    public IEnumerable<SessionRow> Sections(IEnumerable<CodeSession> sessions, string search, string? projectId, bool? archived)
    {
        var rows = Filter(sessions, search, projectId, archived);
        var pinnedProjects = (Projects?.Projects ?? []).Where(project => project.Pinned).Select(project => project.Id)
            .ToHashSet(StringComparer.Ordinal);
        var groups = rows.GroupBy(row => (row.Pinned, Id: row.Pinned ? null : Find(row.Session.Id)?.ProjectId))
            .OrderByDescending(group => group.Key.Pinned)
            .ThenByDescending(group => group.Key.Id != null && pinnedProjects.Contains(group.Key.Id))
            .ThenByDescending(group => group.Key.Id != null);
        foreach (var group in groups)
        {
            var label = group.Key.Pinned ? "Pinned" : group.First().Project ?? "Recent";
            bool first = true;
            foreach (var row in group)
            {
                yield return row with { Heading = first ? label : "" };
                first = false;
            }
        }
    }

    public IEnumerable<SessionRow> Filter(IEnumerable<CodeSession> sessions, string search, string? projectId, bool? archived = false)
    {
        foreach (var item in sessions.OrderByDescending(item => Find(item.Id)?.Pinned == true)
                     .ThenByDescending(item => item.UpdatedAt))
        {
            if (archived.HasValue && IsArchived(item) != archived.Value) continue;
            var relation = Find(item.Id);
            var pinned = relation?.Pinned == true;
            if (projectId == "" && !pinned || !string.IsNullOrEmpty(projectId) && relation?.ProjectId != projectId) continue;

            var project = relation?.ProjectId is { } id ? projects.GetValueOrDefault(id) : null;
            if ($"{project} {item.Title} {item.Repository} {item.Branch} {item.Host} {item.State}"
                .Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
                yield return new SessionRow(item, pinned, project);
        }
    }
}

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
                    current.Folders.Add(segment, child = new DirectoryNode());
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
