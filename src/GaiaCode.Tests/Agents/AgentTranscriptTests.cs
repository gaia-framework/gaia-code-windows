using System.Net;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Agents;

public sealed class AgentTranscriptTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(1);
    private static readonly Specialist Member = new(new("worker", "Layout", "Review mobile", "Code", "running", At));

    private static CodeAgentMessage Row(string id, string text = "Observation", string role = "assistant") =>
        new(id, role, text, At);

    [Fact]
    public async Task PagesKeepTheProvidedOrderAcrossOverlapsAndTimestampTies()
    {
        var pages = new Queue<CodeAgentPage>([
            new([Row("3"), Row("4")], "older"),
            new([Row("1", role: "lead"), Row("2", role: "tool"), Row("3")], "oldest"),
            new([Row("0", role: "status")], "older"),
            new([Row("4", "Updated"), Row("5")], "next")
        ]);
        var cursors = new List<string?>();
        using var view = new AgentTranscript("run", Member, (run, agent, previous, _) =>
        {
            Assert.Equal("run", run);
            Assert.Equal("worker", agent);
            cursors.Add(previous);
            return Task.FromResult(pages.Dequeue());
        });

        await view.LoadAsync();
        Assert.True(view.HasEarlier);
        await view.LoadAsync(earlier: true);
        var retained = view.Messages[0];
        await view.LoadAsync(earlier: true);
        Assert.False(view.HasEarlier);
        await view.LoadAsync(earlier: true);
        await view.LoadAsync();
        Assert.Equal([null, "older", "oldest", null], cursors);
        Assert.Equal(["0", "1", "2", "3", "4", "5"], view.Messages.Select(item => item.Message.Id));
        Assert.Equal("Updated", view.Messages[4].Text);
        Assert.Same(retained, view.Messages[1]);
        Assert.Equal("Lead agent", view.Messages[1].Speaker);
        Assert.True(view.Messages[2].Plain);
        Assert.Equal("Layout", view.Messages[3].Speaker);
        Assert.False(view.HasEarlier);
    }

    [Fact]
    public async Task NoMessagesLabelFollowsWorkerCompletionWhileThePageStaysOpen()
    {
        using var view = new AgentTranscript("run", Member, (_, _, _, _) => Task.FromResult(new CodeAgentPage([])));
        await view.LoadAsync();
        Assert.Contains("available yet", view.Notice);

        await view.LoadAsync(active: false);
        Assert.Contains("No saved conversation", view.Notice);
    }

    [Fact]
    public async Task FullMessagesReplaceSavedPreviewsAsEachPageArrives()
    {
        using var view = new AgentTranscript("run", Member, (_, _, cursor, _) =>
            Task.FromResult(cursor == null
                ? new CodeAgentPage([Row("answer")], "older")
                : new CodeAgentPage([Row("task", role: "lead")])));

        Assert.False(view.HasAnswer);
        Assert.False(view.HasAssignment);

        await view.LoadAsync();
        Assert.True(view.HasAnswer);
        Assert.False(view.HasAssignment);

        await view.LoadAsync(earlier: true);
        Assert.True(view.HasAnswer);
        Assert.True(view.HasAssignment);
    }

    [Fact]
    public async Task RefreshWithNoOverlapDoesNotSpliceUnrelatedPagesTogether()
    {
        var pages = new Queue<CodeAgentPage>([
            new([Row("a")]),
            new([Row("z")], "before-z"),
            new([Row("b"), Row("n")], "before-b")
        ]);
        using var view = new AgentTranscript("run", Member, (_, _, _, _) => Task.FromResult(pages.Dequeue()));
        await view.LoadAsync();
        await view.LoadAsync();
        Assert.Equal("z", Assert.Single(view.Messages).Message.Id);
        Assert.True(view.HasEarlier);
        await view.LoadAsync(earlier: true);
        Assert.Equal(["b", "n", "z"], view.Messages.Select(item => item.Message.Id));
    }

    [Fact]
    public async Task ClosingThePageCancelsReadsAndLateResponsesCannotRestoreHistory()
    {
        var pending = new TaskCompletionSource<CodeAgentPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        int requests = 0;
        using var view = new AgentTranscript("run", Member, (_, _, _, cancellation) =>
        {
            token = cancellation;
            requests++;
            return pending.Task;
        });
        var initial = view.LoadAsync();
        Assert.True(view.Loading);
        await view.LoadAsync();
        Assert.Equal(1, requests);
        view.Dispose();
        Assert.True(token.IsCancellationRequested);
        pending.SetResult(new([Row("x")]));
        await initial;
        Assert.Empty(view.Messages);
        Assert.False(view.Loading);
    }

    [Fact]
    public async Task OldServersAndTransientFailuresLeaveTheReportAndCursorAvailable()
    {
        int request = 0;
        var member = new Specialist(Member.Agent with { Summary = "Labels fit." });
        using var view = new AgentTranscript("run", member, (_, _, _, _) => ++request switch
        {
            1 => throw new HttpRequestException("Unsupported", null, HttpStatusCode.NotFound),
            2 => Task.FromResult<CodeAgentPage>(new([Row("b")], "previous")),
            3 => throw new IOException("Temporary"),
            _ => Task.FromResult<CodeAgentPage>(new([Row("a")]))
        });
        await view.LoadAsync();
        Assert.Contains("No saved conversation", view.Notice);
        Assert.Equal("Labels fit.", member.Summary);
        await view.LoadAsync();
        await view.LoadAsync(earlier: true);
        Assert.True(view.HasEarlier);
        Assert.Equal("b", Assert.Single(view.Messages).Message.Id);
        await view.LoadAsync(earlier: true);
        Assert.False(view.HasEarlier);
        Assert.Empty(view.Notice);
        Assert.Equal(["a", "b"], view.Messages.Select(item => item.Message.Id));
    }
}
