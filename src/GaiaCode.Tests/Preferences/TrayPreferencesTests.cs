using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Preferences;

public sealed class TrayPreferencesTests
{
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
