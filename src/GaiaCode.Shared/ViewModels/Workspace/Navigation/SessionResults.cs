namespace GaiaCode.ViewModels;

/// <summary>Filter counts and visible rows share a single searched, project-scoped snapshot.</summary>
public sealed record SessionResults(SessionRow[] Current, SessionRow[] Archived)
{
    public SessionRow[] Active { get; } = Current.Where(row => row.Session.InProgress).ToArray();

    public SessionRow[] Attention { get; } = Current.Where(row => row.NeedsAttention).ToArray();

    public SessionRow[] Review { get; } = Current.Where(row => row.Session.State == "review").ToArray();

    public SessionRow[] Select(bool archived, bool attention, bool active, bool ready)
    {
        if (archived) return Archived;
        if (attention) return Attention;
        if (active) return Active;
        return ready ? Review : Current;
    }
}
