using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.LinkedTasks;

public sealed class LinkedTasksTests
{
    private static readonly CodeCapabilities Access = new(true, 1, true, true,
        [new("pc", "Local", "main", "PC", Local: true), new("remote", "Remote", "main", "Server")],
        ["rerun"], Projects: true, Models: ["one", "two"], TurnModels: true, WorktreeStatus: true);

    private static CodeSession TaskRow(string id) => new(id, $"Title {id}", "Repo", "main", "PC", "one", "review",
        5, DateTimeOffset.UnixEpoch, Review: new("r5", "private patch", false, [new("suite", "passed", "ok")]),
        TargetId: id == "a" ? "pc" : "remote", History: [new("original prompt", "private summary")]);

    private sealed class Peer : ICheckGroupClient
    {
        public Func<string, CodeSession> Read { get; set; } = TaskRow;
        public Func<LinkedOperation, Task<CodeSession>> Reply { get; set; } = Accepted;
        public bool Current { get; set; } = true;
        public int Verified { get; private set; }
        public List<LinkedOperation> Writes { get; } = [];
        public CodeProjects Organization { get; set; } = new([new("group", "Work", true)],
            [new("a", false, "group"), new("b", false, null, 4), new("hidden", true, "group", 5)], 1);

        public Task<CodeProjects> ProjectsAsync(CancellationToken token) => Task.FromResult(Organization);

        public CodeCapabilities Grant { get; set; } = Access with { CheckBatches = true };

        public Task<CodeCapabilities?> RefreshAccessAsync(CancellationToken token) =>
            Task.FromResult<CodeCapabilities?>(Grant);

        public Task<CodeProjects> SaveChecksAsync(long version, CodeSession[] reviews, CancellationToken token)
        {
            Assert.Equal(Organization.Version, version);
            var saved = reviews.Select(row => new CodeLinkedCheck(row.Id, row.Version, row.Review!.Revision, Guid.NewGuid()));
            Organization = Organization with { Version = version + 1, CheckBatch = saved.ToArray() };
            return Task.FromResult(Organization);
        }

        public Task<CodeProjects> ForgetChecksAsync(long version, CancellationToken token)
        {
            Assert.Equal(Organization.Version, version);
            Organization = Organization with { Version = version + 1, CheckBatch = null };
            return Task.FromResult(Organization);
        }

        public Task<CodeProjects> LinkAsync(long version, string first, string second, CancellationToken token)
        {
            Assert.Equal(Organization.Version, version);
            CodeLinkedCheck Snapshot(string id)
            {
                var row = Read(id);
                return new(id, row.Version, row.Review!.Revision, Guid.NewGuid());
            }
            Organization = Organization with { Version = version + 1, LinkedChecks = [Snapshot(first), Snapshot(second)] };
            return Task.FromResult(Organization);
        }

        public Task<CodeProjects> UnlinkAsync(long version, CancellationToken token)
        {
            Assert.Equal(Organization.Version, version);
            Organization = Organization with { Version = version + 1, LinkedChecks = null };
            return Task.FromResult(Organization);
        }

        public static Task<CodeSession> Accepted(LinkedOperation item)
            => Task.FromResult(item.Destination with { Version = item.Destination.Version + 1 });

        public Task<CodeSession> ReadAsync(string id, CancellationToken token) => Task.FromResult(Read(id));

        public Task<bool> IsCurrentAsync(CodeSession session, CancellationToken token)
        {
            Verified++;
            return Task.FromResult(Current);
        }

        public Task<CodeSession> SendAsync(LinkedOperation operation, CancellationToken token)
        {
            Writes.Add(operation);
            return Reply(operation);
        }
    }

    private static LinkedTasksViewModel Group(Peer peer) =>
        new(peer, peer.Grant, peer.Organization, Enumerable.Range(1, 9).Select(i => TaskRow($"r{i}")).ToArray());

    [Fact]
    public async Task LinkedReviewsExposeOnlyTheirOwnPullRequestLinks()
    {
        var peer = new Peer
        {
            Read = id => TaskRow(id) with
            {
                Github = true, Destination = $"github.com/owner/{id}",
                PullRequest = $"https://github.com/owner/{id}/pull/41", PullRequestReady = id == "b"
            }
        };
        var model = await Pair(peer, Access);
        var first = new LinkedTaskCard(model, 0);
        var second = new LinkedTaskCard(model, 1);
        Assert.Equal("PR #41  ·  Draft", first.PullRequestTitle);
        Assert.Equal("PR #41  ·  Ready for review", second.PullRequestTitle);
        Assert.Equal("https://github.com/owner/a/pull/41", first.PullRequestLink?.AbsoluteUri);
        Assert.Equal("https://github.com/owner/b/pull/41", second.PullRequestLink?.AbsoluteUri);
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task CompletedLinkedTasksKeepReviewActionsAndTheirActualSummary()
    {
        var peer = new Peer { Read = id => TaskRow(id) with { Message = "Ready for review." } };
        var card = new LinkedTaskCard(await Pair(peer, Access), 0);
        Assert.Equal("Completed  ·  one", card.State);
        Assert.Empty(card.Message);
        Assert.Equal("private summary", card.Summary);
        Assert.True(card.ShowReview);
        Assert.False(card.HasPullRequest);
    }

    [Fact]
    public async Task GroupResumesOnlyMatchingReceiptsAfterReopening()
    {
        var peer = new Peer();
        await Group(peer).StartGroupAsync(["r1", "r2", "r3"]);
        var saved = peer.Organization.CheckBatch!;
        Assert.Equal(saved.Select(row => row.RequestId), peer.Writes.Select(write => write.RequestId));
        peer.Writes.Clear();
        peer.Read = id => id switch
        {
            "r1" => TaskRow(id) with { Version = 6 },
            "r2" => TaskRow(id) with { Review = TaskRow(id).Review! with { Revision = "changed" } },
            _ => TaskRow(id)
        };
        var model = Group(peer);
        await model.RefreshGroupAsync();
        Assert.Empty(peer.Writes);
        await model.ResumeGroupAsync();
        Assert.Equal(saved[2].RequestId, Assert.Single(peer.Writes).RequestId);
        Assert.Equal(2, model.GroupRows.Count(row => row.Status.StartsWith("Skipped", StringComparison.Ordinal)));
        await model.ForgetGroupAsync();
        Assert.False(model.GroupSaved);
        Assert.Single(peer.Writes);
    }

    [Fact]
    public async Task GroupBoundsAndAccessChangesFailClosed()
    {
        var peer = new Peer();
        var model = Group(peer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.StartGroupAsync(["r1", "r1"]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.StartGroupAsync(["r1"]));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            model.StartGroupAsync(model.GroupChoices(null).Select(row => row.Id).ToArray()));
        peer.Read = id => TaskRow(id) with { Version = 7 };
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.StartGroupAsync(["r1", "r2"]));
        peer.Read = TaskRow;
        peer.Grant = peer.Grant with { Actions = [] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.StartGroupAsync(["r1", "r2"]));
        Assert.Null(peer.Organization.CheckBatch);
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task GroupStopsAfterAccessDenialAndRejectsReplacedReceipts()
    {
        var peer = new Peer
        {
            Reply = _ => throw new HttpRequestException("denied", null, HttpStatusCode.Forbidden)
        };
        var model = Group(peer);
        await model.StartGroupAsync(["r1", "r2", "r3", "r4"]);
        Assert.Equal(2, peer.Writes.Count);
        Assert.Equal("Not sent", model.GroupRows[^1].Status);
        await peer.SaveChecksAsync(peer.Organization.Version, [TaskRow("r1"), TaskRow("r2")], default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ResumeGroupAsync());
        Assert.Equal(2, peer.Writes.Count);
    }

    private static async Task<LinkedTasksViewModel> Pair(Peer peer, CodeCapabilities? capabilities = null)
    {
        var model = new LinkedTasksViewModel(peer, capabilities ?? Access, peer.Organization,
            [TaskRow("a"), TaskRow("b"), TaskRow("hidden")]);
        model.Select(null, "a", "b");
        await model.LoadAsync();
        return model;
    }

    [Fact]
    public async Task PairedChecksUseSavedRequestIdsAndForgetLeavesTasksAlone()
    {
        var peer = new Peer();
        var model = await Pair(peer, Access with { LinkedChecks = true });
        await model.CheckAsync(null);
        Assert.Equal(peer.Organization.LinkedChecks!.Select(row => row.RequestId), peer.Writes.Select(row => row.RequestId));
        Assert.Equal(0, model.PendingCount);
        await model.ForgetAsync();
        Assert.Null(peer.Organization.LinkedChecks);
        Assert.Null(model.SavedPair);
        Assert.Equal(2, peer.Writes.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResumeRevalidatesBothReviewsAndOnlyDispatchesTheUnchangedTask(bool newerVersion)
    {
        var peer = new Peer();
        var saved = await peer.LinkAsync(1, "a", "b", default);
        var model = await Pair(peer, Access with { LinkedChecks = true });
        Assert.Empty(peer.Writes);
        Assert.Equal(2, model.PendingCount);
        peer.Read = id =>
        {
            var row = TaskRow(id);
            if (id == "b") return row;

            return newerVersion
                ? row with { Version = 6 }
                : row with { Review = row.Review! with { Revision = "other" } };
        };
        await model.ResumeAsync();
        var write = Assert.Single(peer.Writes);
        Assert.Equal("b", write.Destination.Id);
        Assert.Equal(saved.LinkedChecks![1].RequestId, write.RequestId);
        Assert.Equal(0, model.PendingCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ResumeAsync());
    }

    [Fact]
    public async Task ChangedRevisionClearsLocalRetryAndSavedCheckEligibility()
    {
        var peer = new Peer { Reply = _ => throw new HttpRequestException() };
        await peer.LinkAsync(1, "a", "b", default);
        var model = await Pair(peer, Access with { LinkedChecks = true });
        Assert.Contains("Pending check", new LinkedTaskCard(model, 0).Notice);
        await model.CheckAsync(0);
        Assert.True(model.HasPending);
        peer.Read = id => TaskRow(id) with { Review = TaskRow(id).Review! with { Revision = "other" } };
        await model.LoadAsync();
        Assert.False(model.HasPending);
        Assert.Equal(0, model.PendingCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.RetryAsync(0));
        Assert.Single(peer.Writes);
    }

    [Fact]
    public async Task ChangedPairOrReviewDoesNotDispatch()
    {
        var peer = new Peer();
        var model = await Pair(peer, Access with { LinkedChecks = true });
        peer.Read = id => TaskRow(id) with { Version = 6 };
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.CheckAsync(null));
        await model.LoadAsync();
        Assert.Equal(2, model.PendingCount);
        await peer.LinkAsync(2, "a", "b", default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ResumeAsync());
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task FiltersArchivedAndDuplicateChoices()
    {
        var model = await Pair(new Peer());
        Assert.Equal(["a", "b"], model.Candidates(null).Select(item => item.Id));
        Assert.Equal("a", Assert.Single(model.Candidates("group")).Id);
        Assert.Equal("b", Assert.Single(model.Candidates(null, "a")).Id);
        Assert.Throws<ArgumentException>(() => model.Select(null, "a", "a"));
        Assert.Throws<InvalidOperationException>(() => model.Select("group", "a", "b"));
    }

    [Fact]
    public async Task LostSecondReplyRetriesOnlyItsOwnRequestAndSurvivesRefresh()
    {
        var peer = new Peer { Reply = op => op.Destination.Id == "b" ? throw new HttpRequestException() : Peer.Accepted(op) };
        var model = await Pair(peer);
        await model.CheckAsync(null);
        Assert.Equal(6, model.Side(0).Session!.Version);
        Assert.Equal("r5", peer.Writes[1].Destination.Review!.Revision);
        Assert.NotEqual(peer.Writes[0].RequestId, peer.Writes[1].RequestId);
        Assert.False(model.CanHandoff(0));
        Assert.Throws<InvalidOperationException>(() => model.Select(null, null, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.CheckAsync(null));
        await model.LoadAsync();
        Assert.Same(peer.Writes[1], model.Side(1).Retry);
        peer.Reply = Peer.Accepted;
        await model.RetryAsync(1);
        Assert.Same(peer.Writes[1], peer.Writes[2]);
        Assert.False(model.HasPending);
        Assert.Equal(3, peer.Writes.Count);
    }

    [Fact]
    public async Task OneUnreadableTaskDoesNotBlockTheOtherCheck()
    {
        var peer = new Peer { Read = id => id == "a" ? throw new GaiaApiException("private", HttpStatusCode.Forbidden) : TaskRow(id) };
        var model = await Pair(peer);
        Assert.Null(model.Side(0).Session);
        Assert.False(model.CanHandoff(1));
        await model.CheckAsync(1);
        Assert.Equal("b", Assert.Single(peer.Writes).Destination.Id);
        peer.Read = TaskRow;
        await model.LoadAsync();
        Assert.NotNull(model.Side(0).Session);
    }

    [Fact]
    public async Task RetryingALinkedHandoffPreservesTheApprovedReasoningChoice()
    {
        var peer = new Peer { Reply = _ => throw new HttpRequestException("lost response") };
        var model = await Pair(peer, Access with
        {
            ReasoningEfforts = new() { ["two"] = ["low", "high"] }
        });
        model.SelectHandoffModel(1, "two");
        model.HandoffReasoning.Choose(new("high"));
        await model.HandoffAsync(1, "Check the filters", "two");
        var sent = Assert.Single(peer.Writes);
        Assert.Equal("high", sent.Reasoning.Level);
        Assert.True(model.HasPending);

        model.HandoffReasoning.Choose(new("low"));
        peer.Reply = Peer.Accepted;
        await model.RetryAsync(1);
        Assert.Equal(sent, peer.Writes[1]);
        Assert.False(model.HasPending);
    }

    [Fact]
    public async Task LocalHandoffRetryRechecksWorktreeAndKeepsTheOriginalRequest()
    {
        var peer = new Peer { Reply = _ => throw new HttpRequestException("lost response") };
        var model = await Pair(peer);
        await model.HandoffAsync(0, "Check the filters", "two");
        var sent = Assert.Single(peer.Writes);
        Assert.True(model.HasPending);

        peer.Current = false;
        peer.Reply = Peer.Accepted;
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.RetryAsync(0));
        Assert.Single(peer.Writes);
        Assert.Same(sent, model.Side(0).Retry);

        peer.Current = true;
        await model.RetryAsync(0);
        Assert.Equal(3, peer.Verified);
        Assert.Same(sent, peer.Writes[1]);
        Assert.False(model.HasPending);
    }

    [Fact]
    public async Task LocalHandoffRequiresFreshnessAndTheExplicitChoice()
    {
        var peer = new Peer { Current = false };
        var model = await Pair(peer);
        Assert.Equal("private summary", model.PeerSummary(0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.HandoffAsync(0, "  ", "two"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.HandoffAsync(0, new string('x', 4001), "one"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.HandoffAsync(0, "go", "unknown"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.HandoffAsync(0, "go", "two"));
        Assert.Empty(peer.Writes);
        peer.Current = true;
        await model.HandoffAsync(0, "  Approved text only  ", "two");
        var sent = Assert.Single(peer.Writes);
        Assert.Equal("Approved text only", sent.Instructions);
        Assert.Equal("two", sent.Model);
        Assert.Equal("a", sent.Destination.Id);
        Assert.Equal(2, peer.Verified);
    }

    [Fact]
    public async Task LegacyModelsAndAutomatedOrInterruptedDestinationsFailClosed()
    {
        var peer = new Peer();
        var model = await Pair(peer, Access with { TurnModels = false, WorktreeStatus = false });
        Assert.False(model.CanHandoff(0));
        Assert.Equal("one", Assert.Single(model.Models(1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.HandoffAsync(1, "edited", "two"));
        peer.Read = id => id == "a" ? TaskRow(id) with { Routine = new("id", "daily", "checks", "revision") }
            : TaskRow(id) with { InterruptedBase = "base" };
        model = await Pair(peer);
        Assert.True(model.CanCheck(0));
        Assert.False(model.CanHandoff(0));
        Assert.False(model.CanHandoff(1));
        peer.Read = id => TaskRow(id) with { QueuedPrompt = "waiting" };
        await model.LoadAsync();
        Assert.False(model.CanCheck(0));
        Assert.False(model.CanHandoff(0));
        Assert.Empty(peer.Writes);
    }

    [Theory]
    [InlineData(403, false)]
    [InlineData(409, false)]
    [InlineData(422, false)]
    [InlineData(408, true)]
    [InlineData(429, true)]
    [InlineData(503, true)]
    public async Task OnlyUnconfirmedOperationsOfferRetry(int status, bool pending)
    {
        var peer = new Peer { Reply = _ => throw new GaiaApiException("private", (HttpStatusCode)status) };
        var model = await Pair(peer);
        await model.HandoffAsync(1, "edited", "two");
        Assert.Equal(pending, model.HasPending);
        Assert.DoesNotContain("private", model.Side(1).Notice);
        Assert.True(model.CanCheck(0));
        peer.Read = _ => throw new GaiaApiException("private", HttpStatusCode.Forbidden);
        await model.LoadAsync();
        Assert.False(model.HasPending);
    }

    [Fact]
    public async Task RejectsWrongTargetAndConcurrentDispatch()
    {
        var wait = new TaskCompletionSource<CodeSession>();
        var peer = new Peer { Reply = _ => wait.Task };
        var model = await Pair(peer);
        var dispatch = model.CheckAsync(1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.CheckAsync(1));
        wait.SetResult(TaskRow("b") with { TargetId = "pc" });
        await dispatch;
        Assert.Single(peer.Writes);
        Assert.Null(model.Side(1).Session);
        Assert.False(model.HasPending);
    }
}
