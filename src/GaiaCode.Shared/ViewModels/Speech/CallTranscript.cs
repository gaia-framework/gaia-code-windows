using Gaia.Sdk.Code;
using System.Collections.ObjectModel;

namespace GaiaCode.ViewModels;

public sealed record TranscriptLine(CodeVoiceMessage Message, string? FoldedStatus = null)
{
    public string Id => Message.Id;

    public string Text => Message.Text;

    public string Author => Message.Speaker switch
    {
        _ when Receipt || FoldedStatus != null => "Task status",
        "assistant" => "Voice assistant",
        _ => "You"
    };

    private const string LegacyPrefix = "Code · ";

    public bool Receipt => Message.Speaker == "assistant" && (Message.Kind == "status" ||
        Message.Kind == null && Text.StartsWith(LegacyPrefix, StringComparison.Ordinal));

    public string DisplayText => FoldedStatus ?? (Receipt && Text.StartsWith(LegacyPrefix, StringComparison.Ordinal)
        ? Text[LegacyPrefix.Length..] : Text);

    internal DateTimeOffset? FoldedAt { get; init; }

    public DateTimeOffset At => FoldedAt ?? Message.At;

    public string Time => At.ToLocalTime().ToString("t");

    public string Byline => $"{Author} · {Time}";

    public bool HasClip => Message.Clip && Message.Speaker == "assistant";

    private static string SpokenText(string value)
    {
        var text = string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');

        // Realtime models sometimes put quotation marks around the entire status
        // they read. Preserve any quotes inside the message and in the transcript.
        if (text.Length >= 2 && (text[0], text[^1]) is ('"', '"') or ('“', '”'))
            text = text[1..^1].Trim().TrimEnd('.');

        return text;
    }

    public bool MatchesReceipt(TranscriptLine other) =>
        Receipt != other.Receipt && Message.Speaker == other.Message.Speaker && Message.CallId == other.Message.CallId &&
        (Message.At - other.Message.At).Duration() <= TimeSpan.FromSeconds(30) &&
        string.Equals(SpokenText(DisplayText), SpokenText(other.DisplayText), StringComparison.Ordinal);
}

public sealed record SavedCall(string? CallId, TranscriptLine[] Messages)
{
    public string Label => CallId == null ? "Earlier call history" : Messages[0].At.ToLocalTime().ToString("G");

    public string Preview
    {
        get
        {
            var first = Messages.FirstOrDefault(line => line.Message.Speaker == "user") ?? Messages[0];
            var text = first.DisplayText.AsSpan().Trim();
            var end = text.IndexOfAny('\r', '\n');
            return (end < 0 ? text : text[..end]).TrimEnd().ToString();
        }
    }
}

/// <summary>Pair spoken updates with their task status within one user turn of one call.</summary>
public sealed class CallTranscript
{
    private readonly List<CodeVoiceMessage> messages = [];
    private readonly Dictionary<(string? CallId, string Id), int> indices = [];

    public ObservableCollection<TranscriptLine> Lines { get; } = [];

    public SavedCall[] SavedCalls() => Lines.GroupBy(line => line.Message.CallId)
        .Select(group => new SavedCall(group.Key, group.ToArray()))
        .Reverse()
        .OrderByDescending(call => call.Messages[0].At)
        .ToArray();

    public void Clear()
    {
        Lines.Clear();
        messages.Clear();
        indices.Clear();
    }

    public void Add(CodeVoiceMessage message)
    {
        var key = (message.CallId, message.Id);
        if (indices.TryGetValue(key, out int index))
        {
            var current = messages[index];
            if (current == message || current.Clip && !message.Clip)
                return;

            messages[index] = message;
            Reconcile(index);
            return;
        }

        // A provider can finalize the user's transcript after delivering its reply.
        // Keep equal timestamps in arrival order and avoid rebuilding rows for normal appends.
        int position = messages.Count;
        while (position > 0 && messages[position - 1].CallId == message.CallId &&
            messages[position - 1].At > message.At)
            position--;

        if (position == messages.Count)
        {
            indices.Add(key, position);
            messages.Add(message);
            Append(Lines, new(message));
            return;
        }

        messages.Insert(position, message);
        for (int i = position; i < messages.Count; i++)
            indices[(messages[i].CallId, messages[i].Id)] = i;

        Reconcile(position);
    }

    // A late user utterance can split a previously matched pair. Keep the originals
    // and update only changed rows, so unrelated replay controls retain their state.
    private void Reconcile(int changed)
    {
        // A status can never fold across a user turn. Most late events are
        // clips for the current reply, so start after the last unaffected
        // user row instead of replaying hours of earlier conversation.
        int first = 0;
        int offset = Lines.Count;
        while (offset > 0)
        {
            var prior = Lines[offset - 1].Message;
            if (prior.Speaker == "user" && indices.TryGetValue((prior.CallId, prior.Id), out int index) && index < changed)
            {
                first = index + 1;
                break;
            }

            offset--;
        }

        var rows = new List<TranscriptLine>(messages.Count - first);
        for (int i = first; i < messages.Count; i++)
            Append(rows, new(messages[i]));

        for (int i = 0; i < rows.Count; i++)
        {
            if (offset + i >= Lines.Count)
                Lines.Add(rows[i]);
            else if (Lines[offset + i] != rows[i])
                Lines[offset + i] = rows[i];
        }

        while (Lines.Count > offset + rows.Count)
            Lines.RemoveAt(Lines.Count - 1);
    }

    private static void Append(IList<TranscriptLine> rows, TranscriptLine line)
    {
        if (line.Message.Speaker == "assistant" && TryFoldReceipt(rows, line)) return;
        rows.Add(line);
    }

    private static bool TryFoldReceipt(IList<TranscriptLine> rows, TranscriptLine line)
    {
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            var prior = rows[i];
            if (prior.Message.CallId != line.Message.CallId || prior.Message.Speaker != "assistant" ||
                line.At - prior.At > TimeSpan.FromSeconds(30))
                break;

            if (prior.FoldedStatus == null && !(prior.HasClip && line.HasClip) && prior.MatchesReceipt(line))
            {
                rows[i] = FoldReceipt(prior, line);
                return true;
            }

            // Only other status lines can intervene. Legacy entries without a
            // call ID remain eligible for adjacent matching only.
            if (line.Message.CallId == null || !prior.Receipt && prior.FoldedStatus == null)
                break;
        }

        return false;
    }

    private static TranscriptLine FoldReceipt(TranscriptLine prior, TranscriptLine line)
    {
        var receipt = line.Receipt ? line : prior;
        var spoken = line.Receipt ? prior : line;
        return (spoken.HasClip ? spoken : receipt) with
        {
            FoldedStatus = receipt.DisplayText,
            FoldedAt = prior.At
        };
    }
}
