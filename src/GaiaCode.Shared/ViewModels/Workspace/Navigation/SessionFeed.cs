using System.Collections.ObjectModel;

namespace GaiaCode.ViewModels;

public static class SessionFeed
{
    // Progress updates often change UpdatedAt. Keep rows under the pointer until
    // the user explicitly filters, refreshes or switches tasks.
    public static SessionRow[] KeepOrder(IReadOnlyList<SessionRow> previous, SessionRow[] incoming)
    {
        if (incoming.Length != previous.Count) return incoming;

        var updates = incoming.ToDictionary(row => row.Session.Id, StringComparer.Ordinal);
        var ordered = new SessionRow[previous.Count];
        for (var index = 0; index < previous.Count; index++)
        {
            var row = previous[index];
            if (!updates.TryGetValue(row.Session.Id, out var update)) return incoming;
            ordered[index] = update;
        }

        return ordered;
    }

    // Replace only changed records. Rebind once if the visible IDs or order
    // change, so filtering never briefly duplicates a row under the pointer.
    public static bool TryRefresh(ObservableCollection<SessionRow> rows, SessionRow[] items)
    {
        if (rows.Count != items.Length) return false;
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Session.Id != items[index].Session.Id) return false;
        }

        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index] != items[index]) rows[index] = items[index];
        }

        return true;
    }
}
