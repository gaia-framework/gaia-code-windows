using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed class Navigator
{
    private readonly Dictionary<string, CodeAssignment> assignments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> projects = new(StringComparer.Ordinal);

    public CodeProjects? Projects { get; private set; }

    public IReadOnlyList<ProjectChoice> Filters { get; } = [new(null, "All sessions"), new("", "Pinned")];

    public ProjectChoice[] Choices { get; private set; } = [];

    public void Load(CodeProjects? value)
    {
        Projects = value;
        Choices = [.. (value?.Projects ?? [])
            .OrderByDescending(item => item.Pinned)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => new ProjectChoice(item.Id, item.Name, item.Pinned))];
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
        => Sections(Filter(sessions, search, projectId, archived));

    public IEnumerable<SessionRow> Sections(IEnumerable<SessionRow> rows)
    {
        var pinnedProjects = (Projects?.Projects ?? []).Where(project => project.Pinned).Select(project => project.Id)
            .ToHashSet(StringComparer.Ordinal);
        var groups = DistinguishTitles(rows).GroupBy(row => (row.Pinned, Id: row.Pinned ? null : Find(row.Session.Id)?.ProjectId))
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

    // Compare the leading text that fits in a typical two-line sidebar title.
    // Only visible tasks compete for a label. An ordinary row keeps its timestamp.
    private static SessionRow[] DistinguishTitles(IEnumerable<SessionRow> rows)
    {
        var items = rows.ToArray();
        if (items.Length < 2) return items;

        static string Prefix(string title) => title[..Math.Min(title.Length, 36)];

        var collisions = Enumerable.Range(0, items.Length)
            .GroupBy(index => (items[index].Repository, Prefix(items[index].Title)))
            .Where(group => group.Count() > 1);
        foreach (var group in collisions)
        {
            var members = group.ToArray();
            var references = members.Select(index => ConversationViewModel.DisplayBranch(items[index].Branch)).ToArray();
            if (references.Any(branch => branch.Length is 0 or > 13) ||
                references.Distinct(StringComparer.OrdinalIgnoreCase).Count() != members.Length)
                references = SessionReferences(items, members);

            for (var index = 0; index < members.Length; index++)
            {
                var position = members[index];
                items[position] = items[position] with { Reference = references[index] };
            }
        }

        return items;
    }

    private static string[] SessionReferences(SessionRow[] rows, int[] members)
    {
        var ids = members.Select(index => rows[index].Session.Id).ToArray();
        var labels = ids.Select(id => "#" + id[^Math.Min(id.Length, 8)..]).ToArray();
        if (labels.Distinct(StringComparer.OrdinalIgnoreCase).Count() == labels.Length) return labels;

        // If even the short IDs collide, use a stable order independent of activity.
        Array.Sort(ids, members, StringComparer.Ordinal);
        return Enumerable.Range(1, members.Length).Select(index => $"#{index}").ToArray();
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
            var pinned = relation?.Pinned is true;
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
        {
            var fields = $"{project} {item.Title} {item.Repository} {item.Branch} {item.Host}";
            return Contains($"{fields} {item.State}") ||
                item.State == "review" && Contains($"{fields} {SessionStatus.Label(item)}");
        }

        return Contains(project) || Contains(item.Title) || Contains(item.Repository) ||
            Contains(item.Branch) || Contains(item.Host) || Contains(item.State) || Contains(SessionStatus.Label(item));
    }
}
