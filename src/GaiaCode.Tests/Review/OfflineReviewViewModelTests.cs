using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Review;

public sealed class OfflineReviewViewModelTests
{
    private static MemoryStream Snapshot(int checks = 1)
    {
        var review = new CodeReview("rev", null, false, Enumerable.Repeat(
            new CodeCheck("unit", "passed", "private output"), checks).ToArray());
        var session = new CodeSession("id", "Snapshot", "Repo", "main", "Host", "model",
            "review", 1, DateTimeOffset.UnixEpoch, Message: "Summary", Review: review);
        return new(JsonSerializer.SerializeToUtf8Bytes(session, GaiaJson.Options));
    }

    [Fact]
    public async Task CloseEmptiesBoundTextAndSelection()
    {
        var model = new OfflineReviewViewModel();
        await using var stream = Snapshot();
        await model.OpenAsync(stream);
        Assert.Equal("Snapshot", model.Heading);
        Assert.Equal("rev", model.SelectedCaption);
        Assert.Equal("Completed", model.Sections[1].Caption);
        model.SelectedSection = model.Sections[^1];
        Assert.Equal("private output", model.SelectedText);
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        model.CloseCommand.Execute(null);
        Assert.Empty(model.SelectedCaption);
        Assert.Empty(model.SelectedText);
        Assert.Empty(model.Sections);
        Assert.Empty(model.Heading);
        Assert.Empty(model.Location);
        Assert.Contains(nameof(model.SelectedText), changes);
    }

    [Fact]
    public async Task RejectedSnapshotDoesNotReplaceCurrentReview()
    {
        var model = new OfflineReviewViewModel();
        await using var accepted = Snapshot(200);
        await model.OpenAsync(accepted);
        var selected = model.SelectedSection;
        await using var excessive = Snapshot(201);
        await Assert.ThrowsAsync<InvalidDataException>(() => model.OpenAsync(excessive));
        await using var oversized = new MemoryStream(new byte[2 * 1024 * 1024 + 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => model.OpenAsync(oversized));
        Assert.Same(selected, model.SelectedSection);
        Assert.Equal(202, model.Sections.Length);
    }
}
