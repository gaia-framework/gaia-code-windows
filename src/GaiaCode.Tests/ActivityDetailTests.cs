using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests;

public sealed class ActivityDetailTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 12, 30, 0, TimeSpan.Zero);
    private static readonly CodeRunEntry Edit = new("tool", "Updated file", Start)
    {
        Id = Guid.NewGuid().ToString(), Operation = "edit", State = "completed", Path = "src/main.js",
        Additions = 12, Deletions = 3, HasDetail = true
    };
    private static readonly CodeRunEntry Check = new("tool", "Ran tests", Start)
    {
        Id = Guid.NewGuid().ToString(), Operation = "check", State = "completed", Command = "npm test", HasDetail = true
    };
    private static CodeTurn Turn(params CodeRunEntry[] entries) => new("Test", "")
    {
        Activity = new("run", Start, "running", entries)
    };

    [Fact]
    public void GroupsOnlyAdjacentToolsAndCountsFilesByPath()
    {
        var run = RunActivityViewModel.FromTurn(Turn(Edit, Edit with { Id = "another" },
            Edit with { Id = "second", Path = "src/grid.js" },
            Edit with { Id = "third", Operation = "read" }, Check, Check, Check,
            new("progress", "Checking results", Start),
            Check with { State = "failed" },
            new("reasoning", "Public reasoning summary", Start),
            Check with { State = "running" },
            new("compaction", "Compacted", Start), Edit with { State = "stopped" }))!;
        Assert.Equal(5, run.Updates.Length);
        Assert.Equal("Edited 2 files, read a file, ran 3 commands", run.Updates[0].Text);
        Assert.Equal("Completed", run.Updates[0].Status);
        Assert.Null(run.Updates[0].VisibleTools);
        Assert.Equal("main.js", run.Updates[0].Tools[0].Label);
        Assert.Equal("+12", run.Updates[0].Tools[0].Added);
        Assert.Equal("−3", run.Updates[0].Tools[0].Removed);
        Assert.Equal("npm test", run.Updates[0].Tools[^1].Label);
        Assert.False(run.Updates[1].IsGroup);
        Assert.Equal("Failed", run.Updates[2].Status);
        Assert.Equal("Running", run.Updates[3].Status);
        Assert.Equal("Stopped", run.Updates[4].Status);
    }

    [Fact]
    public async Task IsolatedToolOpensDirectlyAndNormalizesOnlyTheJsDiffPreamble()
    {
        var group = Assert.Single(RunActivityViewModel.FromTurn(Turn(Edit))!.Updates);
        Assert.False(group.IsGroup);
        Assert.False(group.IsMessage);
        var row = Assert.Single(group.VisibleTools!);
        const string separator = "===================================================================";
        var patch = $"{separator}\n--- a/src/main.js\n+++ b/src/main.js\n@@ -1,1 +1,1 @@\n-old\n+{separator}\n";
        await row.ToggleAsync((_, _) => Task.FromResult(new CodeRunDetail(false, patch)));
        var file = Assert.Single(row.Capture!.Files);
        Assert.Equal("src/main.js", file.Path);
        Assert.Equal(3, file.Lines.Length);
        Assert.Equal(separator, file.Lines[^1].Text);
        Assert.Equal("+", file.Lines[^1].Marker);
    }

    [Fact]
    public async Task PreservesOpenDetailsAcrossPollingAndDropsThemWhenClosed()
    {
        var run = RunActivityViewModel.FromTurn(Turn(Edit, Check))!;
        var updates = Assert.Single(run.Updates);
        updates.Toggle();
        var row = updates.VisibleTools![0];
        await row.ToggleAsync((_, _) => Task.FromResult(new CodeRunDetail(true, "@@ -1 +1 @@\n-a\n+b\n")));
        Assert.Equal("a", row.Capture!.Files[0].Lines[1].Text);
        Assert.NotEmpty(row.Capture.Notice);
        var current = RunActivityViewModel.FromTurn(Turn(Edit, Check, new("progress", "Done", Start)), run)!;
        Assert.Same(row, current.Updates[0].VisibleTools![0]);
        current.Updates[0].Toggle();
        Assert.Null(row.Capture);
        Assert.Null(current.Updates[0].VisibleTools);
        var next = RunActivityViewModel.FromTurn(Turn(Edit, Check), current)!;
        Assert.Null(next.Updates[0].VisibleTools);
    }

    [Fact]
    public async Task PollingReusesStableTimelineAndCancelsReplacedOperations()
    {
        var turn = Turn(Edit);
        var previous = RunActivityViewModel.FromTurn(turn)!;
        var operation = previous.Updates.Single().Tools.Single();
        var reply = new TaskCompletionSource<CodeRunDetail>();
        CancellationToken captured = default;
        var pending = operation.ToggleAsync((_, token) =>
        {
            captured = token;
            return reply.Task;
        });
        var refreshed = turn with { Activity = turn.Activity! with { Entries = [Edit with { }] } };
        Assert.Same(previous, RunActivityViewModel.FromTurn(refreshed, previous));
        Assert.False(captured.IsCancellationRequested);
        var changed = RunActivityViewModel.FromTurn(turn with { Activity = turn.Activity! with { Entries = [Check] } }, previous);
        Assert.NotSame(previous, changed);
        Assert.True(captured.IsCancellationRequested);
        reply.SetResult(new(false, Output: "Stale result"));
        await pending;
        Assert.Null(operation.Capture);
    }

    [Fact]
    public async Task LateAndUnavailableResponsesDoNotRevealPrivateErrorsOrOverwriteNewData()
    {
        var row = new ToolActivity(Check);
        var response = new TaskCompletionSource<CodeRunDetail>();
        var first = row.ToggleAsync((_, _) => response.Task);
        row.Close();
        await row.ToggleAsync((_, _) => Task.FromResult(new CodeRunDetail(false, Output: "fresh")));
        response.SetResult(new(false, Output: "late"));
        await first;
        Assert.Equal("fresh", row.Capture?.Output);
        row.Close();
        await row.ToggleAsync((_, _) => throw new HttpRequestException("private response"));
        Assert.DoesNotContain("private", row.Capture!.Notice);

        var missing = new ToolActivity(Edit with { HasDetail = false });
        await missing.ToggleAsync((_, _) => throw new InvalidOperationException());
        Assert.Null(missing.Capture);
        Assert.False(new ToolActivity(Edit with { Path = "../outside" }).HasPath);
    }

    [Fact]
    public void ContextIsOnlyTheLastRequestOfTheLatestTurnAndUsesTheUsableWindow()
    {
        var context = new CodeRunContext(33, 100, 12, 88, "estimated", Start);
        var turn = Turn(Edit);
        var snapshot = turn with { Activity = turn.Activity! with { Context = context, InputTokens = 9400 } };
        var session = new CodeSession("id", "Demo", "Repo", "main", "QA", "Model", "review", 2, Start, History: [snapshot]);
        var model = new ConversationViewModel(session);
        Assert.Equal("≈38%", model.Run!.Context?.Label);
        Assert.Contains("12 reserved for output", model.Run.Context!.Description);
        Assert.Equal("38%", ContextUsage.From(context with { Accuracy = "measured" })?.Label);
        Assert.Null(ContextUsage.From(context with { UsableTokens = 0 }));
        Assert.Null(ContextUsage.From(context with { Accuracy = "unknown" }));
        Assert.Null(ContextUsage.From(context with { InputTokens = -2 }));
        Assert.Null(ContextUsage.From(context with { InputTokens = 101 }));
        var next = new ConversationViewModel(session with { History = [snapshot, turn] }, model);
        Assert.Null(next.Run!.Context);
        Assert.Equal("≈38%", next.History.Single().Run!.Context?.Label);
    }

    [Fact]
    public void PairingOnlyRenewsOnceNearExpiryWhenActiveAndAdvertised()
    {
        var pairing = new PairingRenewal();
        var expiry = Start.AddHours(1);
        pairing.Schedule(Start, expiry, true);
        Assert.False(pairing.TryBegin(Start.AddMinutes(54), expiry, true, true));
        Assert.False(pairing.TryBegin(Start.AddMinutes(55), expiry, false, true));
        Assert.False(pairing.TryBegin(Start.AddMinutes(55), expiry, true, false));
        pairing.RecordInput(Start.AddMinutes(55));
        Assert.True(pairing.TryBegin(Start.AddMinutes(56), expiry, true, false));
        Assert.False(pairing.TryBegin(Start.AddMinutes(57), expiry, true, true));
        pairing.Schedule(Start, expiry, false);
        Assert.False(pairing.TryBegin(Start.AddMinutes(59), expiry, true, true));
        pairing.Schedule(Start, Start.AddMinutes(4), true);
        Assert.False(pairing.TryBegin(Start.AddSeconds(95), Start.AddMinutes(4), true, true));
        Assert.True(pairing.TryBegin(Start.AddMinutes(2), Start.AddMinutes(4), true, true));
        pairing.Schedule(Start, expiry, true);
        Assert.False(pairing.TryBegin(expiry, expiry, true, true));
    }
}
