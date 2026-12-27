using Gaia.Sdk.Code;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests;

public sealed class ConversationWindowTests
{
    private static CodeSession Session(CodeTurn[] history) =>
        new("task", "Test", "Calendar", "main", "Managed", "qa", "review", 1,
            DateTimeOffset.UnixEpoch, History: history);

    [Fact]
    public void DraftActionsRequireTheExactTurnInTheCurrentSession()
    {
        var window = new ConversationWindow();
        var session = Session([new("First", "Old"), new("Last", "Latest")]);
        window.Accept("task", new(session), true);
        var first = Assert.Single(window.Rows);
        Assert.True(window.Contains("task", first));
        Assert.False(window.Contains("other", first));

        window.Accept("other", new(session), true);
        Assert.False(window.Contains("other", first));
        var current = Assert.Single(window.Rows);
        window.Clear();
        Assert.False(window.Contains("other", current));
    }

    [Fact]
    public void OneHundredThousandLegacyTurnsAreProjectedInBoundedWindowsInBothDirections()
    {
        var source = Enumerable.Range(0, 100000)
            .Select(index => new CodeTurn($"Turn {index}", $"Answer {index}")).ToArray();
        var session = Session(source);
        var current = new ConversationViewModel(session);
        Assert.Equal(39, current.History.Length);
        var window = new ConversationWindow();
        window.Accept("task", current, true);
        Assert.Equal(99999, window.LatestIndex);

        while (window.HasEarlier)
        {
            int previous = window.Start;
            window.Apply(ConversationWindow.LocalPage(session, previous, true)!, true);
            Assert.Equal(previous - 40, window.Start);
            Assert.Same(source[window.Start], window.Rows[0].Turn);
            Assert.True(window.Rows.Count <= 120);
        }

        Assert.Equal(0, window.Start);
        while (window.HasLater)
        {
            int previous = window.End;
            window.Apply(ConversationWindow.LocalPage(session, previous, false)!, false);
            Assert.InRange(window.End - previous, 1, 40);
            Assert.Same(source[window.End - 1], window.Rows[^1].Turn);
            Assert.True(window.Rows.Count <= 120);
        }

        Assert.Equal(99999, window.End);
        Assert.True(window.HasAnswer(99998, "Answer 99998"));
        Assert.False(window.HasAnswer(38, "Answer 99998"));
    }

    [Fact]
    public void RemoteWindowKeepsItsPlaceDuringNewWorkAndDiscardsStaleResponses()
    {
        var session = Session([new("Next", "Current"), new("Last", "Latest")]) with
        {
            HistoryStart = 99998,
            HistoryTotal = 100000
        };
        var window = new ConversationWindow();
        window.Accept("task", new(session), true);
        Assert.Equal(99998, Assert.Single(window.Rows).Index);
        Assert.Null(ConversationWindow.LocalPage(session, 99998, true));
        window.Apply(new(0, 100000, [new("First", "Old")]), false, true);
        var first = Assert.Single(window.Rows);
        window.Accept("task", new(session with { HistoryStart = 99999, HistoryTotal = 100001 }), false);
        Assert.Equal(0, window.Start);
        Assert.Same(first, window.Rows[0]);
        Assert.False(window.HasEarlier);
        Assert.True(window.HasLater);
        Assert.Throws<InvalidDataException>(() => window.Apply(new(5, 100001, [new("Wrong", "")]), false));
        Assert.Equal(0, window.Start);

        window.Latest();
        Assert.False(window.HasLater);
        Assert.Equal(99999, window.Start);
        window.Accept("other", new(Session([])), false);
        Assert.Empty(window.Rows);
        Assert.Equal(0, window.Total);
    }

    [Fact]
    public void IncomingTurnKeepsEarlierRowsAndPromotesThePreviousLiveMessage()
    {
        var window = new ConversationWindow();
        var session = Session([new("One", "First"), new("Two", "Working")]);
        window.Accept("task", new(session), true);
        var first = Assert.Single(window.Rows);

        var update = Session([new("One", "First"), new("Two", "Completed"), new("Three", "Latest")]);
        window.Accept("task", new(update), false);

        Assert.Same(first, window.Rows[0]);
        Assert.True(window.HasAnswer(1, "Completed"));
        Assert.False(window.HasLater);
        Assert.Equal(2, window.LatestIndex);
    }

    [Theory]
    [InlineData(TrayBehavior.Disabled, false, false)]
    [InlineData(TrayBehavior.IconOnly, false, false)]
    [InlineData(TrayBehavior.Minimize, true, false)]
    [InlineData(TrayBehavior.Close, false, true)]
    [InlineData(TrayBehavior.MinimizeAndClose, true, true)]
    public void CannotHideWithoutAnIconOrDuringQuit(TrayBehavior value, bool minimize, bool close)
    {
        Assert.Equal(close, TrayPreferences.ShouldHide(value, false, true, false));
        Assert.Equal(minimize, TrayPreferences.ShouldHide(value, true, true, false));
        Assert.False(TrayPreferences.ShouldHide(value, true, false, false));
        Assert.False(TrayPreferences.ShouldHide(value, false, false, false));
        Assert.False(TrayPreferences.ShouldHide(value, false, true, true));
    }

    [Fact]
    public void DevicePreferenceDefaultsToNormalWindowBehaviorAndSurvivesRestart()
    {
        string path = Path.GetTempFileName();
        try
        {
            var store = new TrayPreferences(path);
            Assert.Equal(TrayBehavior.IconOnly, store.Load());
            Assert.True(store.Save(TrayBehavior.MinimizeAndClose));
            Assert.Equal(TrayBehavior.MinimizeAndClose, new TrayPreferences(path).Load());
            File.WriteAllText(path, "123");
            Assert.Equal(TrayBehavior.IconOnly, store.Load());
        }
        finally { File.Delete(path); }
    }
}
