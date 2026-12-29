namespace GaiaCode.ViewModels;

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
