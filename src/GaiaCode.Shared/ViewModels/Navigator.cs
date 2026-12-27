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
    private bool HasQuestion => ConversationViewModel.OpenQuestion(Session) != null;
    private bool HasApproval => Session is { State: "running", Approval: not null };
    private bool HasQueue => Session.State == "running" && !string.IsNullOrWhiteSpace(Session.QueuedModel);
    public string SidebarLabel => HasApproval ? $"Approval · {Repository}" : HasQuestion ? $"Question · {Repository}" :
        HasQueue ? $"Follow-up queued · {Repository}" :
        $"{Repository} · {(Session.State == "review" ? "Review" : Session.StateLabel)}";
    public string PinLabel => Pinned ? "Unpin session" : "Pin session";
    public string Activity => (HasApproval ? "Approval · " : HasQuestion ? "Question · " : "") +
        Session.StateLabel + (HasQueue ? " · Follow-up queued" : "");
    public string ActivityIcon => HasApproval ? "\uEA18" : HasQuestion ? "\uE897" : HasQueue ? "\uE823" : Session.State switch
    {
        "running" => "\uE768",
        "queued" => "\uE823",
        "blocked" or "failed" => "\uE7BA",
        "review" => "\uE8A5",
        _ => "\uE8D7"
    };

    public string Updated
    {
        get
        {
            var time = Session.UpdatedAt.ToLocalTime();
            var today = DateTimeOffset.Now;
            return time.ToString(time.Date == today.Date ? "t" : time.Year == today.Year ? "MMM d" : "d");
        }
    }

    public string Details => $"{Title}\n{Label}\n{Branch}\n{Status}";
    public string Status => $"{Activity}  ·  {Session.UpdatedAt.ToLocalTime():G}";
}

public sealed record SessionGroup(string Heading, List<SessionRow> Rows)
{
    public static List<SessionGroup> FromRows(IEnumerable<SessionRow> rows)
    {
        var groups = new List<SessionGroup>();
        foreach (var row in rows)
        {
            if (groups.Count == 0 || row.StartsGroup)
                groups.Add(new SessionGroup(row.Heading, []));

            groups[^1].Rows.Add(row);
        }

        return groups;
    }
}

public sealed record ProjectChoice(string? Id, string Title, bool Pinned = false)
{
    public string Icon => Id switch
    {
        null => "\uE8A9",
        "" => "\uE718",
        _ => Pinned ? "\uE840" : "\uE8B7"
    };

    public string AccessibleTitle => Pinned ? $"Pinned project, {Title}" : Title;
    public string Caption => Pinned ? $"📌  {Title}" : Title;
}

public sealed class Navigator
{
    private readonly Dictionary<string, CodeAssignment> assignments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> projects = new(StringComparer.Ordinal);

    public CodeProjects? Projects { get; private set; }

    public IReadOnlyList<ProjectChoice> Filters { get; } = [new(null, "All sessions"), new("", "Pinned")];

    public ProjectChoice[] Choices => [.. (Projects?.Projects ?? [])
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
                yield return first ? row with { Heading = label } : row;
                first = false;
            }
        }
    }

    public IEnumerable<SessionRow> Filter(IEnumerable<CodeSession> sessions, string search, string? projectId, bool? archived = false)
        => Matches(sessions, search.Trim(), projectId, archived)
            .OrderByDescending(row => row.Pinned)
            .ThenByDescending(row => row.Session.UpdatedAt);

    private IEnumerable<SessionRow> Matches(IEnumerable<CodeSession> sessions, string search, string? projectId, bool? archived)
    {
        foreach (var item in sessions)
        {
            var relation = Find(item.Id);
            if (archived.HasValue && (relation?.ArchivedVersion == item.Version) != archived.Value) continue;
            var pinned = relation?.Pinned == true;
            if (projectId == "" && !pinned || !string.IsNullOrEmpty(projectId) && relation?.ProjectId != projectId) continue;

            var project = relation?.ProjectId is { } id ? projects.GetValueOrDefault(id) : null;
            if (search.Length == 0 || MatchesSearch(item, project, search))
                yield return new SessionRow(item, pinned, project);
        }
    }

    private static bool MatchesSearch(CodeSession item, string? project, string search)
    {
        bool Contains(string? field) => field?.Contains(search, StringComparison.OrdinalIgnoreCase) == true;

        // Preserve phrase searches spanning adjacent fields. Single words can
        // be checked directly without assembling a string per task per keystroke.
        if (search.Contains(' '))
            return Contains($"{project} {item.Title} {item.Repository} {item.Branch} {item.Host} {item.State}");

        return Contains(project) || Contains(item.Title) || Contains(item.Repository) ||
            Contains(item.Branch) || Contains(item.Host) || Contains(item.State);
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
