using Gaia.Sdk.Code;
using GaiaCode.Models;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Media;

public sealed class PromptAttachmentTests
{
    private static PromptAttachment Media(string type = "image/png", int bytes = 84)
        => new(new(Guid.NewGuid(), "Layout", type, bytes),
            _ => throw new InvalidOperationException("Selection and validation must not read the payload."));

    [Fact]
    public void DraftUsesOnlyTheAdvertisedKindsOfTheSelectedModel()
    {
        var capabilities = new CodeCapabilities(true, 1, true, true, [], Model: "Vision",
            Models: ["Vision", "Live", "Text"])
        {
            MediaInputs = new()
            {
                ["Vision"] = ["image"],
                ["Live"] = ["audio", "video", "image"],
                ["Hidden"] = ["audio", "image"]
            }
        };

        var draft = new PromptAttachments();
        var audio = Media("audio/wav");
        draft.Add([Media(), audio]);
        Assert.NotNull(draft.Unsupported(null, "Live"));
        Assert.NotNull(draft.Unsupported(capabilities, "Hidden"));
        Assert.NotNull(draft.Unsupported(capabilities, "Text"));
        Assert.Contains("audio", draft.Unsupported(capabilities, "Vision"));
        Assert.Null(draft.Unsupported(capabilities, "Live"));
        Assert.Equal(2, draft.Items.Length);

        draft.Remove(audio.File.Id);
        Assert.Null(draft.Unsupported(capabilities, "Vision"));
        Assert.NotNull(draft.Unsupported(capabilities with { CanCreate = false }, "Vision"));
    }

    [Fact]
    public void UnsupportedFilesAreCountedWithoutPuttingLongPathsInTheComposer()
    {
        var audio = Media("audio/wav");
        var image = Media();
        var draft = new PromptAttachments();
        draft.Add([audio with { File = audio.File with { Name = new string('x', 175) + ".wav" } }, image]);

        Assert.Equal("Switch models or remove the 2 marked files.", draft.Unsupported([]));
        Assert.Equal("Switch models or remove the unsupported audio file.", draft.Unsupported(["image"]));
        draft.Remove(audio.File.Id);
        Assert.Null(draft.Unsupported(["image"]));
    }

    [Fact]
    public void RejectedBatchesLeaveTheExistingDraftIntact()
    {
        var draft = new PromptAttachments();
        var image = Media();
        draft.Add([image]);
        var expected = draft.Items;
        Assert.Throws<InvalidDataException>(() => draft.Add([image]));
        Assert.Throws<InvalidDataException>(() => draft.Add([Media(), Media("text/html")]));
        Assert.Throws<InvalidDataException>(() => draft.Add([Media(bytes: 20 * 1024 * 1024 + 1)]));
        Assert.Throws<InvalidDataException>(() => draft.Add([Media("audio/mp4", 32 * 1024 * 1024 + 1)]));
        Assert.Throws<InvalidDataException>(() => draft.Add([Media("video/mp4", CodeAttachment.TotalByteLimit)]));
        Assert.Throws<InvalidDataException>(() => draft.Add([.. Enumerable.Range(0, 20).Select(_ => Media())]));
        Assert.Same(expected, draft.Items);
        draft.Add([.. Enumerable.Range(0, 19).Select(_ => Media())]);
        Assert.Equal(20, draft.Items.Length);
    }

    [Fact]
    public void TaskRefreshPreservesDraftAndProjectsMediaWithoutRetainingItInTheSidebar()
    {
        var model = new WorkbenchViewModel();
        var old = Media("audio/mpeg").File;
        var latest = Media().File;
        var turn = new CodeTurn("A", "B") { Attachments = [old] };
        var session = new CodeSession("id", "Chat", "Calendar", "main", "Managed", "Live",
            "running", 1, DateTimeOffset.UtcNow, History: [turn, new("Q", "A") { Attachments = [latest] }])
        {
            QueuedPrompt = "Compare",
            QueuedAttachments = [Media("video/mp4").File]
        };
        model.Accept(session);
        model.Attachments.Add([Media()]);
        Assert.Equal(latest, Assert.Single(model.Conversation.Attachments!));
        Assert.Equal(old, Assert.Single(Assert.Single(model.Conversation.History).Attachments!));
        Assert.Null(Assert.Single(model.Sessions).QueuedAttachments);
        Assert.Null(Assert.Single(model.Sessions).History);

        var other = Media().File;
        model.Accept(session with { Version = 2, History = [turn with { Attachments = [other] }, session.History![1]] });
        Assert.Equal(other, Assert.Single(Assert.Single(model.Conversation.History).Attachments!));
        Assert.True(model.Attachments.HasItems);
        model.ClearSelection();
        Assert.False(model.Attachments.HasItems);
        Assert.Null(model.Conversation.Attachments);
    }
}
