using System.Collections.ObjectModel;

namespace GaiaCode.ViewModels;

public sealed record SessionGroup(string Heading, ObservableCollection<SessionRow> Rows)
{
    // Progress updates often change UpdatedAt. Keep rows under the pointer until
    // the user explicitly filters, refreshes or switches tasks.
    public static SessionRow[] KeepOrder(SessionRow[] previous, SessionRow[] incoming)
    {
        if (incoming.Length != previous.Length) return incoming;

        var updates = incoming.ToDictionary(row => row.Session.Id, StringComparer.Ordinal);
        var ordered = new SessionRow[previous.Length];
        for (var index = 0; index < previous.Length; index++)
        {
            var row = previous[index];
            if (!updates.TryGetValue(row.Session.Id, out var update) ||
                row.Project != update.Project || row.Pinned != update.Pinned)
                return incoming;

            ordered[index] = update.Heading == row.Heading ? update : update with { Heading = row.Heading };
        }

        return ordered;
    }

    // Keep WinUI's collection view, scroll offset and item containers when the
    // same sections are visible. A filter or group boundary change needs a rebind.
    public static bool TryRefresh(IReadOnlyList<SessionGroup> groups, SessionRow[] items)
    {
        var offset = 0;
        foreach (var group in groups)
        {
            if (offset >= items.Length || group.Heading != items[offset].Heading) return false;
            offset += group.Rows.Count;
        }

        if (offset != items.Length || groups.Count != items.Count(row => row.StartsGroup)) return false;

        offset = 0;
        foreach (var rows in groups.Select(group => group.Rows))
        {
            for (var index = 0; index < rows.Count; index++)
            {
                var row = items[offset++];
                if (rows[index] != row) rows[index] = row;
            }
        }

        return true;
    }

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
