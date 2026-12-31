using GaiaCode.Models;
using GaiaCode.Services;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using System.Net;
using Xunit;

namespace GaiaCode.Tests.Browser;

public sealed class SharedBrowserTests
{
    [Fact]
    public void ChromeListingAcceptsOnlyAnExactExtensionId()
    {
        var id = string.Concat(Enumerable.Repeat("abcdefghijklmnop", 2));
        Assert.Equal("https://chromewebstore.google.com/detail/" + id,
            SharedBrowserViewModel.ChromeListing(id)?.AbsoluteUri);
        foreach (var invalid in new[] { null, "", "unpacked", id[1..], id + "a", id.ToUpperInvariant(), new string('q', 32),
            id + "\n", "https://example.test/" + id })
            Assert.Null(SharedBrowserViewModel.ChromeListing(invalid));
    }

    private sealed class Browser : IBrowserLink
    {
        public readonly CodeBrowserTarget Files = new("files", "Files", "workspace");
        public readonly CodeBrowserTarget Site = new("sites", "Private", "private", ["https://example.test"]);
        public CodeBrowserTarget[] Additional { get; set; } = [];
        public readonly List<string> Calls = [];
        public TaskCompletionSource? Waiting;
        public Task? PendingFrame { get; init; }
        public HttpStatusCode? Reject;
        public CodeBrowserSession? Page = new("first", 1, "files", "workspace", "Files", "human",
            "index.html", 360, 260, ["click", "navigate", "release", "takeover", "close"], [], [], true, "frame");

        public Task<CodeBrowserCatalog> DiscoverAsync(CancellationToken token)
        {
            Calls.Add("list");
            return Task.FromResult(new CodeBrowserCatalog([Files, Site, .. Additional], Page));
        }

        public Task<CodeBrowserSession> OpenAsync(CodeBrowserTarget target, string? address, BrowserViewport size,
            CancellationToken token)
        {
            Calls.Add("open");
            Page = new("second", 1, target.Id, target.Kind, target.Label, "human", address!, size.Width,
                size.Height, ["close"], [], [], false);
            return Task.FromResult(Page);
        }

        public async Task<CodeBrowserSession> SendAsync(CodeBrowserSession current, CodeBrowserCommand command,
            CancellationToken token)
        {
            Calls.Add(command.Op);
            if (command.Op == "read" && PendingFrame != null) await PendingFrame;
            if (Waiting != null) await Waiting.Task.WaitAsync(token);
            if (Reject.HasValue) throw new GaiaApiException("sensitive details", Reject.Value);

            if (command.Op is "takeover" or "release")
                Page = current with
                {
                    Version = current.Version + 1,
                    Controller = command.Op == "takeover" ? "human" : "agent"
                };

            return Page!;
        }

        public Task StopAsync(CodeBrowserSession current, CancellationToken token)
        {
            Calls.Add("close");
            Page = null;
            return Task.CompletedTask;
        }
    }

    private static CodeSession Reviewed => new("task", "Title", "Files", "main", "Managed", "model", "review",
        1, DateTimeOffset.UtcNow, Review: new("revision", null, false, null));

    [Fact]
    public async Task OnlyAdvertisedTargetsAndActionsAreAllowed()
    {
        var server = new Browser { Page = null };
        using var model = new SharedBrowserViewModel(server);
        model.UpdateTask(Reviewed);

        Assert.False(await model.OpenAsync(server.Files, "index.html", new(400, 300)));
        Assert.True(await model.RefreshAsync());
        Assert.False(await model.OpenAsync(server.Files, "https://example.test", new(400, 300)));
        Assert.True(await model.OpenAsync(server.Files, "index.html", new(400, 300)));
        Assert.False(await model.SendAsync(new("click", X: 0, Y: 0)));
        Assert.True(await model.SendAsync(new("close")));
        Assert.Null(model.Session);
        Assert.Equal(["list", "open", "close"], server.Calls);
    }

    [Fact]
    public async Task OnlyNewWorkspaceLaunchesRequireACompletedReviewSnapshot()
    {
        var server = new Browser { Page = null };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var size = new BrowserViewport(400, 300);
        foreach (var task in new[] { Reviewed with { Review = null }, Reviewed with { State = "running" } })
        {
            model.UpdateTask(task);
            Assert.False(model.CanOpen(server.Files, "index.html"));
            Assert.False(await model.OpenAsync(server.Files, "index.html", size));
            Assert.True(model.CanOpen(server.Site, "https://example.test"));
        }

        model.UpdateTask(Reviewed);
        Assert.True(await model.OpenAsync(server.Files, "index.html", size));
        model.UpdateTask(Reviewed with { State = "running", Review = null });
        Assert.True(await model.RefreshAsync());
        Assert.Equal("workspace", model.Session?.Kind);
        Assert.True(await model.SendAsync(new("close")));
        Assert.False(await model.OpenAsync(server.Files, "index.html", size));
        Assert.True(await model.OpenAsync(server.Site, "https://example.test", size));
        Assert.Equal(["list", "open", "list", "close", "open"], server.Calls);
    }

    [Fact]
    public async Task PauseDropsTheFrameAndStopsPollingWhileAllowingTakeover()
    {
        var server = new Browser();
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        Assert.True(await model.SendAsync(new("release")));
        Assert.False(await model.SendAsync(new("click", X: 0, Y: 0)));
        model.Pause();
        await model.PollAsync();
        Assert.Null(model.Session!.Jpeg);
        Assert.True(await model.SendAsync(new("takeover")));
        Assert.False(model.CanSend("click"));
        Assert.True(await model.RefreshAsync());
        Assert.True(model.CanSend("click"));
        Assert.Equal(["list", "release", "takeover", "list"], server.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task RecoversOwnershipOrClosureWithoutReplayingInput(HttpStatusCode status)
    {
        var server = new Browser { Reject = status };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        server.Page = status == HttpStatusCode.Conflict ? server.Page! with { Version = 2, Controller = "agent" } : null;
        Assert.False(await model.SendAsync(new("click", X: 2, Y: 2)));
        Assert.False(model.CanSend("click"));
        Assert.Equal(server.Page, model.Session);
        Assert.NotEmpty(model.Notice);
        Assert.Equal(["list", "click", "list"], server.Calls);
    }

    [Fact]
    public async Task FailedCallsDoNotExposeDetailsOrRetryUntilUserRefreshes()
    {
        var server = new Browser { Reject = HttpStatusCode.Forbidden };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        await model.PollAsync();
        Assert.True(model.NeedsRefresh);
        Assert.Null(model.Session);
        Assert.Empty(model.Targets);
        Assert.DoesNotContain("sensitive", model.Notice);
        await model.PollAsync();
        Assert.Equal(["list", "read"], server.Calls);
    }

    [Fact]
    public async Task DropsPendingClickWhenPollFindsNewVersion()
    {
        var server = new Browser { Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var reading = model.PollAsync();
        await model.PollAsync();
        var click = model.SendAsync(new("click", X: 3, Y: 4));
        Assert.False(click.IsCompleted);
        server.Page = server.Page! with { Version = 2, Controller = "agent" };
        server.Waiting.SetResult();
        await reading;
        Assert.False(await click);
        Assert.True(model.CanSend("takeover"));
        Assert.Equal(["list", "read"], server.Calls);
    }

    [Fact]
    public async Task DropsQueuedInputWhenTheSessionClosesDuringPolling()
    {
        var server = new Browser { Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var reading = model.PollAsync();
        var click = model.SendAsync(new("click", X: 3, Y: 4));
        Assert.False(click.IsCompleted);

        server.Page = null;
        server.Reject = HttpStatusCode.Gone;
        server.Waiting.SetResult();
        await reading;

        Assert.False(await click);
        Assert.Null(model.Session);
        Assert.False(model.NeedsRefresh);
        Assert.Equal(["list", "read", "list"], server.Calls);
    }

    [Fact]
    public async Task NavigationDuringPollDoesNotBlockTakeover()
    {
        var server = new Browser { Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        server.Page = server.Page! with { Controller = "agent" };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var reading = model.PollAsync();
        var action = model.SendAsync(new("takeover"));
        server.Page = server.Page with { Address = "calendar.html" };
        server.Waiting.SetResult();
        await reading;
        Assert.True(await action);
        Assert.True(model.CanSend("click"));
        Assert.Equal(["list", "read", "takeover"], server.Calls);
    }

    [Fact]
    public async Task TextCannotCrossTabsWhenAPollFinishes()
    {
        var server = new Browser { Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        server.Page = server.Page! with { Tabs = [new("a", "Calendar", true)], Actions = ["text"] };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var reading = model.PollAsync();
        var input = model.SendAsync(new("text", Text: "Schedule"));
        server.Page = server.Page with { Tabs = [new("b", "Calendar", true)] };
        server.Waiting.SetResult();
        await reading;
        Assert.False(await input);
        Assert.NotEmpty(model.Notice);
        Assert.Equal(["list", "read"], server.Calls);
    }

    [Theory]
    [InlineData("release")]
    [InlineData("click")]
    public async Task DropsPendingHandoffOrPointerWhenTheObservedPageChanges(string operation)
    {
        var server = new Browser { Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var reading = model.PollAsync();
        var action = model.SendAsync(operation == "release" ? new("release") : new("click", X: 3, Y: 4));
        server.Page = operation == "release"
            ? server.Page! with { Address = "different.html" }
            : server.Page! with { Width = 700 };
        server.Waiting.SetResult();
        await reading;
        Assert.False(await action);
        Assert.Equal("human", model.Session?.Controller);
        Assert.NotEmpty(model.Notice);
        Assert.Equal(["list", "read"], server.Calls);
    }

    [Fact]
    public async Task StopRemovesOnlyTheConsumedChromeOfferUntilTheNextRefresh()
    {
        var desktop = new CodeBrowserTarget("home", "Home desktop", "chrome");
        var laptop = new CodeBrowserTarget("laptop", "Laptop", "chrome");
        var server = new Browser { Page = null, Additional = [desktop, laptop] };
        using var model = new SharedBrowserViewModel(server);
        var size = new BrowserViewport(400, 300);
        Assert.True(await model.RefreshAsync());
        Assert.True(await model.OpenAsync(desktop, null, size));
        Assert.True(await model.SendAsync(new("close")));
        Assert.DoesNotContain(desktop, model.Targets);
        Assert.True(model.CanOpen(laptop, null));
        Assert.False(await model.OpenAsync(desktop, null, size));
        Assert.Contains("refresh", model.Notice);
        Assert.True(await model.RefreshAsync());
        Assert.True(model.CanOpen(desktop, null));
        Assert.Empty(model.Notice);
        Assert.Equal(["list", "open", "close", "list"], server.Calls);
    }

    [Fact]
    public async Task ChromeOnlySelectsExistingTabsAndDoesNotExpandPendingConsent()
    {
        var server = new Browser { Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var first = new CodeBrowserTab("a", "Calendar", true);
        server.Page = server.Page! with
        {
            Kind = "chrome",
            Address = "https://example.test",
            Tabs = [first, new("b", "Meetings", false)],
            Actions = ["release", "selectTab", "closeTab", "newTab", "close"]
        };
        using var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        Assert.True(model.CanSend("selectTab"));
        Assert.False(model.CanSend("closeTab"));
        Assert.False(model.CanSend("newTab"));
        var reading = model.PollAsync();
        var handoff = model.SendAsync(new("release"));
        server.Page = server.Page with { Tabs = [first, new("c", "Other", false)] };
        server.Waiting.SetResult();
        await reading;
        Assert.False(await handoff);
        Assert.NotEmpty(model.Notice);
        Assert.Equal(["list", "read"], server.Calls);
    }

    [Fact]
    public async Task ClosingWhileWaitingForAPollDropsQueuedInput()
    {
        // The remote read can finish after cancellation. Input must stop waiting immediately.
        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new Browser { PendingFrame = frame.Task };
        var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var reading = model.PollAsync();
        var input = model.SendAsync(new("release"));
        Assert.True(model.Busy);

        model.Dispose();

        Assert.False(await input.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.False(model.Busy);
        Assert.False(reading.IsCompleted);
        frame.SetResult();
        await reading.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Null(model.Session);
        Assert.Equal(["list", "read"], server.Calls);
    }

    [Fact]
    public async Task DismissingTheViewCancelsReadWithoutStoppingTheSession()
    {
        var server = new Browser { Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var model = new SharedBrowserViewModel(server);
        await model.RefreshAsync();
        var reading = model.PollAsync();
        model.Dispose();
        await reading.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Null(model.Session);
        Assert.NotNull(server.Page);
        Assert.False(await model.RefreshAsync());
        Assert.Equal(["list", "read"], server.Calls);
    }
}
