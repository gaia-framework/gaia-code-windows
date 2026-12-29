using System.Collections.ObjectModel;
using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace GaiaCode.ViewModels;

public sealed record AgentLine(CodeAgentMessage Message, string AgentName)
{
    public string Text => Message.Text;
    public string Time => Message.At.LocalDateTime.Date == DateTime.Today
        ? Message.At.ToLocalTime().ToString("T")
        : Message.At.ToLocalTime().ToString("g");
    public bool Plain => Message.Role is "tool" or "status";
    public bool Rich => !Plain;

    public string Speaker => Message.Role switch
    {
        "lead" => "Lead agent",
        "assistant" => AgentName,
        "tool" => "Tool result",
        _ => "Status"
    };
}

public delegate Task<CodeAgentPage> ReadAgentPage(string activityId, string agentId, string? before,
    CancellationToken token);

/// <summary>Only the open specialist owns messages. Closing the page cancels the read and releases its history.</summary>
public sealed class AgentTranscript(string activityId, Specialist agent, ReadAgentPage read) : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<string> visited = new(StringComparer.Ordinal);
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    private string? before;
    private bool disposed;

    public ObservableCollection<AgentLine> Messages { get; } = [];

    // The saved previews are flattened and may be truncated. Prefer complete public messages.
    public bool HasAssignment => !HasEarlier && Messages.FirstOrDefault()?.Message.Role == "lead";

    public bool HasAnswer => Messages.LastOrDefault()?.Message.Role == "assistant";

    public bool HasEarlier => before != null;
    public bool Loading { get; private set; }
    public string Notice { get; private set; } = "";

    public async Task LoadAsync(bool earlier = false, bool? active = null)
    {
        if (disposed || Loading || earlier && before == null) return;

        Loading = true;
        Notice = "";
        var cursor = earlier ? before : null;
        try
        {
            var page = await read(activityId, agent.Agent.Id, cursor, lifetime.Token);
            ApplyPage(page, cursor, active);
        }
        catch (OperationCanceledException) when (disposed)
        {
            // Back, closing the dialog, or changing sessions invalidates the pending response.
        }
        catch (Exception error) when (error is GaiaApiException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed }
            or HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed })
        {
            Notice = "No saved conversation is available for this assignment.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Notice = earlier ? "Couldn’t load earlier messages. Try again." : "Couldn’t load messages. Refresh to retry.";
        }
        finally
        {
            Loading = false;
        }
    }

    private void ApplyPage(CodeAgentPage page, string? cursor, bool? active)
    {
        if (disposed) return;
        var lines = page.Messages.DistinctBy(item => item.Id, StringComparer.Ordinal)
            .Select(item => new AgentLine(item, agent.Name)).ToArray();
        if (cursor == null)
            MergeLatest(lines, page.Before);
        else
            Prepend(lines, cursor, page.Before);

        if (Messages.Count == 0)
            Notice = (active ?? agent.Active) ? "No conversation messages are available yet." :
                "No saved conversation is available for this assignment.";
    }

    private void Prepend(AgentLine[] lines, string cursor, string? previous)
    {
        visited.Add(cursor);
        for (var index = lines.Length - 1; index >= 0; index--)
        {
            if (ids.Add(lines[index].Message.Id)) Messages.Insert(0, lines[index]);
        }

        before = previous != null && !visited.Contains(previous) ? previous : null;
    }

    private void MergeLatest(AgentLine[] lines, string? previous)
    {
        // Keep already loaded pages on a normal refresh. If the newest page no longer overlaps,
        // restart at its cursor so a gap can never look like a continuous conversation.
        int start = Messages.Count - 1;
        while (start >= 0 && (lines.Length == 0 || Messages[start].Message.Id != lines[0].Message.Id))
            start--;

        if (start <= 0)
        {
            if (start < 0 && Messages.Count > 0)
            {
                Messages.Clear();
                ids.Clear();
            }
            visited.Clear();
            before = previous;
            start = 0;
        }

        for (int index = start; index < Messages.Count; index++)
            ids.Remove(Messages[index].Message.Id);

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (start + i >= Messages.Count)
                Messages.Add(line);
            else if (Messages[start + i] != line)
                Messages[start + i] = line;
            ids.Add(line.Message.Id);
        }
        while (Messages.Count > start + lines.Length)
            Messages.RemoveAt(Messages.Count - 1);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        Messages.Clear();
        visited.Clear();
        ids.Clear();
    }
}
