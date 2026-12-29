using Gaia.Sdk.Code;
using GaiaCode.Models;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Speech;

public sealed class SpeechTests
{
    private static readonly CodeSpeechModel[] Models =
    [
        new("one", "model", "One", [new("spring", "Spring"), new("forest", "Forest")], "forest"),
        new("two", "model", "Two", [new("river", "River")])
    ];

    [Fact]
    public void SelectionStaysScopedToEachServerAccountAndDevice()
    {
        string root = Path.Combine(Path.GetTempPath(), $"gaia-speech-{Guid.NewGuid():N}");
        string endpoint = "https://example.test/api/v1";
        var saved = new SpeechPreferences(2, new("one", "model", "spring"), new("two", "model", "river"));
        var store = new SpeechPreferenceStore(root);
        Assert.False(store.Save(endpoint, "", saved));
        Assert.True(store.Save(endpoint, "account-123", saved));
        var file = Directory.GetFiles(root).Single();
        try
        {
            string json = File.ReadAllText(file);
            Assert.DoesNotContain("account-123", json);
            Assert.DoesNotContain("example.test", json);
            Assert.Equal(saved, store.Load(endpoint + "/", "account-123"));
            Assert.Equal(new SpeechPreferences(), store.Load(endpoint, "other"));
            Assert.Equal(new SpeechPreferences(), store.Load("https://other.test/api/v1", "account-123"));
            File.WriteAllText(file, "incomplete");
            Assert.Equal(new SpeechPreferences(), store.Load(endpoint, "account-123"));
        }
        finally
        {
            File.Delete(file);
            Directory.Delete(root);
        }
    }

    [Fact]
    public void InvalidSavedSelectionsRequireAnExplicitChoiceBeforeSendingAudioOrText()
    {
        var picker = new SpeechPicker(Models, new("deleted", "old", "spring"));
        Assert.Null(picker.Choice);
        picker.Provider = picker.Providers[0];
        Assert.Equal(new CodeSpeechSelection("one", "model", "forest"), picker.Choice);
        picker.Provider = picker.Providers[1];
        Assert.Equal("river", picker.Choice?.Voice);
        picker.Voice = Models[0].Voices[0];
        Assert.Null(picker.Choice);
        Assert.Equal("spring", new SpeechPicker(Models, new("one", "model", "spring")).Choice?.Voice);
        Assert.Null(new SpeechPicker(Models, new("one", "model", "river")).Choice);
        Assert.Null(new SpeechPicker([], null).Choice);
    }

    [Fact]
    public void AppearanceAndCodingChangesKeepUnavailableSpeechChoicesForTheNextConnection()
    {
        var saved = new SpeechPreferences(0, new("one", "model", "forest"), new("two", "model", "river"));
        var settings = new SpeechSettings(new([], [Models[0]]), saved) { Theme = 2, CodingModel = "coder" };
        Assert.Null(settings.Call.Choice);
        Assert.Equal(saved with { Theme = 2, CodingModel = "coder" }, settings.Selected);
        var next = new SpeechSettings(new(Models, Models), settings.Selected);
        Assert.Equal("river", next.Call.Choice?.Voice);
        Assert.Equal("coder", next.CodingModel);
    }

    [Fact]
    public void ProvidersFilterModelsAndResetVoicesWithoutChangingTheOtherPicker()
    {
        CodeSpeechModel other = new("one", "mini", "Mini", [new("leaf", "Leaf")]);
        var catalog = new CodeSpeechCatalog([.. Models, other], [Models[0]]);
        var settings = new SpeechSettings(catalog, new());
        var reader = settings.Read;
        Assert.Equal(["one", "two"], reader.Providers.Select(item => item.Id));
        Assert.Equal(["model", "mini"], reader.Models.Select(item => item.Model));
        Assert.Equal("one", Assert.Single(settings.Call.Providers).Id);
        reader.Model = other;
        Assert.Equal("leaf", reader.Choice?.Voice);
        reader.Provider = reader.Providers[1];
        Assert.Equal("two", Assert.Single(reader.Models).Provider);
        Assert.Equal("river", Assert.Single(reader.Voices).Id);
        Assert.Equal(new CodeSpeechSelection("two", "model", "river"), reader.Choice);
        Assert.Equal("forest", settings.Call.Choice?.Voice);
        Assert.Equal(settings.Selected, new SpeechSettings(catalog, settings.Selected).Selected);

        var expired = new SpeechPicker(Models, new("two", "missing", "spring"));
        Assert.Equal("two", expired.Provider?.Id);
        Assert.Null(expired.Choice);
        expired.Model = Models[0];
        Assert.Null(expired.Choice);
    }
}
