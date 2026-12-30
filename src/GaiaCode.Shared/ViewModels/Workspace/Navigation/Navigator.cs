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
            return Contains($"{project} {item.Title} {item.Repository} {item.Branch} {item.Host} {item.State}");

        return Contains(project) || Contains(item.Title) || Contains(item.Repository) ||
            Contains(item.Branch) || Contains(item.Host) || Contains(item.State);
    }
}
