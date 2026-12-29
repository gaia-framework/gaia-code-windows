using Gaia.Sdk.Code;
using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Speech;

public sealed class ClipPlaybackTests
{
    [Fact]
    public async Task StoppingOrReplacingAReaderDropsLateAudioWithoutStoppingTheNewPlayback()
    {
        var played = new List<byte>();
        var playback = new ClipPlayback((clip, _) =>
        {
            played.Add(clip.Audio[0]);
            return Task.CompletedTask;
        });
        var late = new TaskCompletionSource<CodeSpeechAudio>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = playback.ToggleAsync(new(), (_, _) => late.Task);
        var second = new object();
        var gate = new TaskCompletionSource<CodeSpeechAudio>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = playback.ToggleAsync(second, (_, _) => gate.Task);
        late.SetResult(new([1], "audio/wav", 1));
        await first;
        Assert.Same(second, playback.Owner);
        Assert.Empty(played);
        gate.SetResult(new([2], "audio/wav", 1));
        await reading;
        Assert.Equal([2], played);
        Assert.Null(playback.Owner);
    }

    [Fact]
    public async Task PlaybackReadsOnlyOnePartAtATimeAndStopsOnAnInconsistentPartCount()
    {
        var parts = new List<int>();
        var playback = new ClipPlayback((_, _) => Task.CompletedTask);
        await Assert.ThrowsAsync<InvalidDataException>(() => playback.ToggleAsync(new(), (part, _) =>
        {
            parts.Add(part);
            return Task.FromResult(new CodeSpeechAudio([1], "audio/wav", part == 0 ? 2 : 3));
        }));
        Assert.Equal([0, 1], parts);
        Assert.Null(playback.Owner);
    }
}
