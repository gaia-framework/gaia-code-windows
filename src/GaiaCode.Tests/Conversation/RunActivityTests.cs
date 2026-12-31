using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Conversation;

public sealed class RunActivityTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 14, 30, 0, TimeSpan.Zero);

    private static CodeRunActivity Example => new("run-a", Start, "running",
    [
        new("progress", "Preparing a test", Start),
        new("tool", "Running the layout test", Start.AddSeconds(3)),
        new("reasoning", "This check exercises the mobile layout.", Start.AddSeconds(5)),
        new("compaction", "Context automatically compacted", Start.AddSeconds(12)),
        new("internal", "Ignored", Start.AddSeconds(13))
    ]);

    private static CodeTurn Turn => new("Fix the layout", "Fixed", "Calendar QA") { Activity = Example };

    [Fact]
    public void ResolutionsSplitToolsAndUseTheMarkerTimeOncePerAnswer()
    {
        var at = Start.AddSeconds(8);
        var read = new CodeRunEntry("tool", "Read source", Start) { Operation = "read", State = "completed" };
        var edit = read with { Text = "Edited calendar", Operation = "edit", At = at.AddSeconds(1) };
        var marker = new CodeRunEntry("clarification", "Question answered", at) { Id = "clarification:0" };
        var skip = marker with { Text = "Question skipped", Id = "clarification:1" };
        var turn = Turn with
        {
            Clarifications = [new("Which spacing?", "8 px"), new("Which spacing?")],
            Activity = Example with { Entries = [read, marker, skip, marker, skip with { Id = "clarification:9" }, edit] }
        };

        var run = RunActivityViewModel.FromTurn(turn)!;
        Assert.Equal(["tool", "clarification", "clarification", "tool"], run.Timeline.Select(row => row.Kind));
        Assert.Equal(["8 px", "Skipped"], run.Timeline.Where(row => row.IsClarification).Select(row => row.Response));
        Assert.Equal("Which spacing?", run.Timeline[1].Text);
        Assert.Equal(at.ToLocalTime().ToString("T"), run.Timeline[1].Time);
        Assert.Equal("Edited a file", run.Latest);
        Assert.DoesNotContain(run.Updates, row => row.IsClarification);
    }

    [Fact]
    public void PollsReconcileAnswersAndMoveThemIntoEarlierActivityWithoutDuplicatingThem()
    {
        var marker = new CodeRunEntry("clarification", "Question answered", Start) { Id = "clarification:0" };
        var activity = Example with { Entries = [marker, .. Example.Entries] };
        var turn = Turn with { Activity = activity };
        var before = RunActivityViewModel.FromTurn(turn)!;
        Assert.DoesNotContain(before.Timeline, row => row.IsClarification);
        before.Reasoning.Single().ReasoningExpanded = true;
        turn = turn with { Clarifications = [new("Which layout?", "Compact")] };
        var resolved = RunActivityViewModel.FromTurn(turn, before)!;
        Assert.Equal("Compact", resolved.Timeline[0].Response);
        Assert.True(resolved.Reasoning.Single().ReasoningExpanded);
        Assert.Same(resolved, RunActivityViewModel.FromTurn(turn, resolved));

        var session = new CodeSession("id", "Calendar", "Calendar", "main", "QA", "QA", "running", 4, Start,
            History: [turn]);
        var live = new ConversationViewModel(session);
        Assert.Empty(live.Clarifications);
        var later = new ConversationViewModel(session with { History = [turn, new("Follow up", "")] }, live);
        var previous = Assert.Single(later.History);
        Assert.Null(previous.Clarifications);
        Assert.Equal("Compact", Assert.Single(previous.Run!.Timeline, row => row.IsClarification).Response);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 0)]
    public void UnmarkedRepliesAppearInsideUpdatesWithoutInventingATime(long omitted, int replyIndex)
    {
        var activity = Example with { Omitted = omitted, Entries = [Example.Entries[0]] };
        var turn = Turn with { Activity = activity, Clarifications = [new("Confirm?", "Yes")] };
        var run = RunActivityViewModel.FromTurn(turn)!;
        Assert.Equal("Yes", run.Timeline[replyIndex].Response);
        Assert.Empty(run.Timeline[replyIndex].Time);
        Assert.Equal("Preparing a test", run.Latest);
    }

    [Fact]
    public void SummariesStayBetweenOperationsAndOnlyOpenOnExplicitDisclosure()
    {
        var prior = RunActivityViewModel.FromTurn(Turn)!;
        Assert.Equal(["progress", "tool", "reasoning", "compaction"], prior.Timeline.Select(step => step.Kind));
        Assert.False(prior.Timeline[2].ReasoningExpanded);
        prior.Reasoning[0].ReasoningExpanded = true;
        var activity = Example with
        {
            Entries =
            [
                .. Example.Entries,
                new("progress", "Rerunning the checks.", Start.AddSeconds(16)),
                new("reasoning", "Coverage looks good.", Start.AddSeconds(17))
            ]
        };
        var next = RunActivityViewModel.FromTurn(Turn with { Activity = activity }, prior)!;
        Assert.True(next.Timeline[2].ReasoningExpanded);
        Assert.False(next.Timeline[5].ReasoningExpanded);
        Assert.Equal("Rerunning the checks.", next.Latest);
        var another = RunActivityViewModel.FromTurn(Turn with { Activity = activity with { Id = "run-b" } }, next)!;
        Assert.All(another.Timeline, step => Assert.False(step.ReasoningExpanded));
    }

    [Theory]
    [InlineData(0, "Est. 0%")]
    [InlineData(1, "Est. <1%")]
    [InlineData(999, "Est. >99%")]
    [InlineData(1000, "Est. 100%")]
    public void EstimatedLabelsKeepTheQualifierForEdgeCases(long used, string label)
    {
        var snapshot = new CodeRunContext(used, 1200, 200, 1000, "estimated", Start);
        var context = ContextUsage.From(snapshot)!;
        Assert.Equal(label, context.Label);
        Assert.Equal(used / 10m, context.Percent);
    }

    [Fact]
    public void NumberingResetsPerRunAndCountsOnlyReasoningSummaries()
    {
        var activity = Example;
        var populated = activity with
        {
            Entries =
            [
                .. activity.Entries,
                new("reasoning", " ", Start.AddSeconds(14)),
                new("progress", "Checking the result", Start.AddSeconds(15)),
                new("reasoning", "The smaller viewport now fits.", Start.AddSeconds(18))
            ]
        };
        var prior = RunActivityViewModel.FromTurn(Turn with { Activity = populated })!;
        Assert.Equal([1, 2], prior.Reasoning.Select(item => item.Sequence));
        Assert.All(prior.Reasoning, item => Assert.Equal("Reasoning summary", item.Label));
        Assert.All(prior.Reasoning, item => Assert.True(item.HasIndividualDisclosure));
        Assert.Equal(["Reasoning summary 1 of 2", "Reasoning summary 2 of 2"],
            prior.Reasoning.Select(item => item.SummaryTitle));
        Assert.All(prior.Timeline.Where(item => !item.IsReasoning), item => Assert.False(item.ShowSummary));
        var next = RunActivityViewModel.FromTurn(Turn with { Activity = activity with { Id = "run-b" } }, prior)!;
        Assert.Equal(1, Assert.Single(next.Reasoning).Sequence);
        Assert.False(next.Reasoning[0].HasIndividualDisclosure);
        Assert.False(next.Reasoning[0].ShowSummary);
        next.Reasoning[0].ReasoningExpanded = true;
        Assert.True(next.Reasoning[0].ShowSummary);
        Assert.Equal("Reasoning summary", next.Reasoning[0].SummaryTitle);
    }

    [Fact]
    public void PendingToolApprovalTakesPriorityOverQueuedWorkAndAnUnansweredQuestion()
    {
        var row = new CodeSession("demo", "Check dates", "Calendar", "main", "Test", "Calendar QA", "running", 3, Start)
        {
            Approval = new("gate", "Read a file", Start, [new("read", "Check the dates")]),
            Question = new("a", "What language?", []),
            QueuedModel = "Calendar QA"
        };
        Assert.Equal("Approval · Calendar", new SessionRow(row, false, null).SidebarLabel);
        Assert.Equal("Question · Calendar", new SessionRow(row with { Approval = null }, false, null).SidebarLabel);
        Assert.DoesNotContain("Approval", new SessionRow(row with { State = "review" }, false, null).SidebarLabel);
    }

    [Fact]
    public void LatestUpdateExcludesReasoningCompactionAndUnrecognizedKinds()
    {
        var run = RunActivityViewModel.FromTurn(Turn)!;
        Assert.Equal(2, run.Updates.Length);
        Assert.Equal("Running the layout test", run.Latest);
        Assert.Equal("This check exercises the mobile layout.", Assert.Single(run.Reasoning).Text);
        Assert.Equal("Context automatically compacted", Assert.Single(run.Compactions).Text);
        Assert.Equal("Working for 1m 8s", run.Heading(Start.AddSeconds(68)));
        Assert.Equal("Working", run.Heading(Start.AddSeconds(-1)));
        Assert.Empty(run.Omitted);
        Assert.DoesNotContain(run.Details(Start), item => item.Label.Contains("tokens"));
    }

    [Theory]
    [InlineData("completed", "Worked for 1h 1m 1s")]
    [InlineData("failed", "Failed after 1h 1m 1s")]
    [InlineData("stopped", "Stopped after 1h 1m 1s")]
    public void FinishedDurationsAndUsageComeFromTheTurn(string state, string heading)
    {
        var activity = Example with
        {
            FinishedAt = Start.AddSeconds(3661),
            Status = state,
            InputTokens = 0,
            OutputTokens = 23,
            Omitted = 1
        };
        var run = RunActivityViewModel.FromTurn(Turn with { Activity = activity })!;
        Assert.False(run.Running);
        Assert.Empty(run.Latest);
        Assert.Equal(heading, run.Heading(Start.AddDays(1)));
        Assert.Equal("1 earlier update omitted", run.Omitted);
        var values = run.Details(Start).ToDictionary(entry => entry.Label, entry => entry.Value);
        Assert.Equal("1h 1m 1s", values["Duration"]);
        Assert.Equal("0", values["Input tokens"]);
        Assert.Equal("23", values["Output tokens"]);
        Assert.Equal("Calendar QA", values["Model"]);
        Assert.Equal("run-a", values["Run ID"]);
    }

    [Fact]
    public void CompletedMarkerSurvivesNewTurnsWithoutDuplicateSessionStatus()
    {
        var session = new CodeSession("demo", "Test", "Calendar", "main", "Test host",
            "Another model", "review", 6, Start.AddMinutes(2), History:
            [Turn, new("Document it", "Added docs")])
        {
            Compaction = new("compacted", Start.AddSeconds(12))
        };
        var conversation = new ConversationViewModel(session);
        Assert.Empty(conversation.Compaction);
        Assert.Null(conversation.Run);
        Assert.Single(Assert.Single(conversation.History).Run!.Compactions);
        var later = new ConversationViewModel(session with { Compaction = new("compacting", Start.AddMinutes(2)) });
        Assert.StartsWith("Compacting", later.Compaction);
        Assert.Single(Assert.Single(later.History).Run!.Compactions);
    }

    [Fact]
    public void PollingReusesOnlyUnchangedHistoryFromTheSameSession()
    {
        var model = new WorkbenchViewModel();
        var next = new CodeTurn("Recheck", "", "QA");
        var earlier = Turn with { Clarifications = [new("Use 12px?", "Yes")] };
        var session = new CodeSession("demo", "Test", "Calendar", "main", "Test host",
            "Another model", "review", 6, Start.AddMinutes(2), History: [earlier, next]);
        model.Accept(session);
        var prior = model.Conversation.History;
        var copy = earlier with
        {
            Activity = Example with { Entries = [.. Example.Entries] },
            Clarifications = [.. earlier.Clarifications]
        };
        model.Accept(session with { Version = 7, History = [copy, next with { Summary = "Passed" }] });
        Assert.Same(prior, model.Conversation.History);
        model.Accept(session with { Version = 8, History = [copy with { Activity = null }, next] });
        Assert.NotSame(prior, model.Conversation.History);
        var changed = model.Conversation.History;
        model.Accept(model.Current! with { Id = "another" });
        Assert.NotSame(changed, model.Conversation.History);
    }

    [Fact]
    public void LegacyAndIncompleteTurnsDoNotInventTimesOrUsage()
    {
        Assert.Null(RunActivityViewModel.FromTurn(new("Task", "Done")));
        Assert.Null(RunActivityViewModel.FromTurn(Turn with { Activity = Example with { Id = "" } }));
        Assert.Null(RunActivityViewModel.FromTurn(Turn with { Activity = Example with { Status = "unknown" } }));

        var activity = Example with { Status = "completed", InputTokens = -1, Entries = [] };
        var run = RunActivityViewModel.FromTurn(Turn with { Activity = activity })!;
        Assert.Equal("Completed", run.Heading(Start.AddDays(10)));
        Assert.Empty(run.Reasoning);
        Assert.DoesNotContain(run.Details(Start), item => item.Label is "Input tokens" or "Output tokens" or "Duration");
    }
}
