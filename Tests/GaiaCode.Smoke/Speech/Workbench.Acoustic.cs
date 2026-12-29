#if GAIA_SMOKE
using GaiaCode.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    // Explicit local opt-in only. No pairing, service connection or recorded
    // audio file. The probe sends only a quiet sweep to the output device.
    internal static async Task<string> VerifyAcousticPathAsync()
    {
        const int rate = 24_000;
        const int toneLength = rate * 260 / 1000;
        using var devices = new MMDeviceEnumerator();
        using var input = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
        using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        using var monitor = new WasapiLoopbackCapture(output);
        var format = monitor.WaveFormat;
        if (format.Encoding != WaveFormatEncoding.IeeeFloat || format.BitsPerSample != 32 ||
            format.SampleRate % rate != 0 || format.Channels < 1)
            return "INCONCLUSIVE unsupported loopback format. No microphone or playback started.";

        using var audio = new WindowsVoiceAudio();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var samples = new short[rate * 2];
        var rendered = new short[rate * 2];
        var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var chirp = Sweep(rate, toneLength);
        var count = 0;
        var mixCount = 0;
        var packets = 0;
        try
        {
            audio.Play(new byte[960]);
            var elapsed = Stopwatch.StartNew();
            audio.SetMicrophone(true);
            try
            {
                monitor.RecordingStopped += (_, _) => end.TrySetResult();
                monitor.DataAvailable += OnRender;
                monitor.StartRecording();
                await Task.Delay(320, limit.Token);
                Drain();
                audio.Play(MemoryMarshal.AsBytes(chirp.AsSpan()).ToArray());
                var playback = audio.FinishPlaybackAsync(limit.Token);
                while (elapsed.ElapsedMilliseconds < 1250)
                {
                    await Task.Delay(40, limit.Token);
                    Drain();
                }

                await playback;
                Drain();
            }
            finally
            {
                audio.SetMicrophone(false);
                monitor.StopRecording();
                monitor.DataAvailable -= OnRender;
            }

            Ensure(audio.TakeFrame() == null);
            elapsed.Stop();
            await end.Task.WaitAsync(limit.Token);
            var captured = samples.AsSpan(0, count);
            var peak = 0;
            var aboveOne = 0;
            foreach (var sample in captured)
            {
                var value = Math.Abs((int)sample);
                peak = Math.Max(peak, value);
                if (value > 1) aboveOne++;
            }

            return Result("acoustic return", captured, chirp) + "\n" +
                Result("WASAPI render mix", rendered.AsSpan(0, mixCount), chirp) + "\n" +
                $"Input {input.FriendlyName} · endpoint mute {input.AudioEndpointVolume.Mute}\n" +
                $"Output {output.FriendlyName} · endpoint mute {output.AudioEndpointVolume.Mute}\n" +
                $"PCM16 mono, {rate} Hz, {packets} packets, {count} input samples over {elapsed.ElapsedMilliseconds} ms.\n" +
                $"Mic peak {peak}/32768 · samples above one quantization unit {aboveOne}/{count}.\n" +
                $"Render mix {format.SampleRate} Hz, {format.Channels} channels, {mixCount} samples at {rate} Hz.\n" +
                "Output drained. Capture stopped and queue empty. One 260 ms sweep, peak -32 dBFS.\n" +
                "No volume or mute settings changed. Both sample buffers discarded.";
        }
        finally
        {
            Array.Clear(samples);
            Array.Clear(rendered);
        }

        void OnRender(object? sender, WaveInEventArgs args)
        {
            var mix = MemoryMarshal.Cast<byte, float>(args.Buffer.AsSpan(0, args.BytesRecorded));
            var stride = format.Channels * (format.SampleRate / rate);
            for (var i = 0; i < mix.Length && mixCount < rendered.Length; i += stride)
                rendered[mixCount++] = (short)(Math.Clamp(mix[i], -1f, 1f) * short.MaxValue);
            mix.Clear();
        }

        void Drain()
        {
            if (audio.TakeFrame() is not { } frame) return;

            try
            {
                var chunk = MemoryMarshal.Cast<byte, short>(frame.AsSpan());
                chunk.CopyTo(samples.AsSpan(count));
                count += chunk.Length;
                packets++;
            }
            finally
            {
                Array.Clear(frame);
            }
        }
    }

    private static string Result(string stage, ReadOnlySpan<short> captured, short[] chirp)
    {
        var match = Correlation(captured, chirp);
        var control = Correlation(captured, chirp.Reverse().ToArray());
        var status = match > 0.08 && match > 2 * control ? "PASS" : "INCONCLUSIVE";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{status} {stage} · correlation {match:F4} · reversed control {control:F4}");
    }

    private static short[] Sweep(int rate, int length)
    {
        var data = new short[length];
        for (var i = 0; i < length; i++)
        {
            var t = (double)i / rate;
            var phase = 2 * Math.PI * (740 * t + (2600 - 740) * t * i / (2 * length));
            var envelope = Math.Pow(Math.Sin(Math.PI * i / length), 2);
            data[i] = (short)(820 * envelope * Math.Sin(phase));
        }

        return data;
    }

    private static double Correlation(ReadOnlySpan<short> captured, ReadOnlySpan<short> reference)
    {
        double best = 0;
        double power = 0;
        for (var i = 0; i < reference.Length; i += 3)
            power += reference[i] * reference[i];

        for (var offset = 0; offset <= captured.Length - reference.Length; offset += 2)
        {
            double cross = 0;
            double energy = 0;
            for (var i = 0; i < reference.Length; i += 3)
            {
                var value = captured[offset + i];
                cross += reference[i] * value;
                energy += value * value;
            }

            if (energy > 0) best = Math.Max(best, Math.Abs(cross) / Math.Sqrt(power * energy));
        }

        return best;
    }
}
#endif
