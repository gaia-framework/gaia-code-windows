using Gaia.Sdk.Code;
using System.Collections.ObjectModel;

namespace GaiaCode.ViewModels;

/// <summary>Only the active turn and review use the live footer. History positions are absolute for TTS and activity.</summary>
public sealed class ConversationWindow
{
    public const int PageSize = 40;
    public const int Capacity = PageSize * 3;

    private ConversationViewModel? snapshot;
    private string? owner;

    public ObservableCollection<ConversationTurn> Rows { get; } = [];

    public int Total => snapshot?.Total ?? 0;

    public int LatestIndex => Math.Max(0, Total - 1);

    public int Start => Rows.Count == 0 ? LatestIndex : Rows[0].Index;

    public int End => Start + Rows.Count;

    public bool HasEarlier => Start > 0;

    public bool HasLater => End < LatestIndex;

    public void Clear()
    {
        snapshot = null;
        owner = null;
        Rows.Clear();
    }

    public void Accept(string id, ConversationViewModel next, bool follow)
    {
        int previousLatest = LatestIndex;
        bool extendsTail = next.Total > Total && !HasLater;
        bool reset = id != owner || next.Total < Total;
        owner = id;
        snapshot = next;
        if (reset)
        {
            Latest();
            return;
        }

        if (follow && extendsTail)
        {
            // Retain overlapping controls and their expanded run details. A full
            // page normally slides by just one row when a new turn arrives.
            if (next.History.Length == 0 || next.History[0].Index < Start || next.History[0].Index >= End)
            {
                Latest();
                return;
            }

            while (Start < next.History[0].Index)
                Rows.RemoveAt(0);
        }

        if (extendsTail && LatestIndex - previousLatest <= Capacity - Rows.Count)
            AppendTail(next.History, previousLatest);

        RefreshRows(next.History);
    }

    // Preserve controls and disclosure state when polling only the active turn.
    private void RefreshRows(ConversationTurn[] history)
    {
        foreach (var row in history)
        {
            var offset = row.Index - Start;
            if (offset >= 0 && offset < Rows.Count && !Rows[offset].Matches(row.Turn))
                Rows[offset] = row;
        }
    }

    // Keep the old latest visible when someone else submits a turn as we read.
    private void AppendTail(ConversationTurn[] history, int previousLatest)
    {
        int offset = Array.FindIndex(history, item => item.Index == previousLatest);
        if (offset < 0) return;
        for (int i = offset; i < history.Length; i++)
            Rows.Add(history[i]);
    }

    public void Latest()
    {
        Rows.Clear();
        if (snapshot != null)
            foreach (var row in snapshot.History)
                Rows.Add(row);
    }

    public static CodeHistoryPage? LocalPage(CodeSession session, int position, bool earlier)
    {
        // Older servers send the whole session. Slice before constructing any view models.
        var all = session.History ?? [];
        int first = session.HistoryStart ?? 0;
        int count = session.HistoryTotal ?? checked(first + all.Length);
        int start = earlier ? Math.Max(0, position - PageSize) : position;
        int end = earlier ? position : start + Math.Min(PageSize, count - start);
        if (start < first || end - first > all.Length || end < start)
            return null;

        return new(start, count, all.AsSpan(start - first, end - start).ToArray());
    }

    public void Apply(CodeHistoryPage page, bool earlier, bool jump = false)
    {
        ValidatePage(page, earlier, jump);
        int length = Math.Min(page.History.Length, LatestIndex - page.HistoryStart);
        if (jump)
            Rows.Clear();

        if (earlier && !jump)
        {
            for (int index = length - 1; index >= 0; index--)
                Rows.Insert(0, new(page.History[index], page.HistoryStart + index));

            while (Rows.Count > Capacity)
                Rows.RemoveAt(Rows.Count - 1);
        }
        else
        {
            for (int index = 0; index < length; index++)
                Rows.Add(new(page.History[index], page.HistoryStart + index));

            while (Rows.Count > Capacity)
                Rows.RemoveAt(0);
        }
    }

    private void ValidatePage(CodeHistoryPage page, bool earlier, bool jump)
    {
        if (page.HistoryStart < 0 || page.HistoryTotal < Total ||
            page.History is not { Length: > 0 and <= PageSize } || page.HistoryStart > LatestIndex ||
            page.History.Any(turn => turn == null) ||
            page.History.Length > page.HistoryTotal - page.HistoryStart ||
            (!jump && (earlier ? page.HistoryStart + page.History.Length != Start : page.HistoryStart != End)))
            throw new InvalidDataException("Conversation position changed. Reload and try again.");
    }

    public bool Contains(string sessionId, ConversationTurn turn)
    {
        int offset = turn.Index - Start;
        return owner == sessionId && offset >= 0 && offset < Rows.Count && ReferenceEquals(Rows[offset], turn);
    }

    public bool HasAnswer(int index, string summary)
    {
        int offset = index - Start;
        return offset >= 0 && offset < Rows.Count && Rows[offset].Summary == summary;
    }
}
