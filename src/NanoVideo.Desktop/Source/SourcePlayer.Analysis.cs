using System.Buffers;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourcePlayer
{
    public async Task<SourceAudioPreview> AnalyzeAsync(VideoTime start, VideoTime end, int width, bool spectrum,
        CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        if (!double.IsFinite(start) || !double.IsFinite(end) || end <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(end));
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        await analysisGate.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            var preview = new SourceAudioPreview(new float[width], new float[width],
                spectrum ? new byte[checked(width * TimelineAudioBlock.BINS)] : []);
            if (HasAudio)
            {
                audio ??= await analysis.OpenAsync(path, stop.Token).ConfigureAwait(false);
                return await Task.Run(() => FillAsync(audio, preview, start, end, AudioOffsetSeconds, stop.Token), stop.Token)
                    .ConfigureAwait(false);
            }
            return preview;
        }
        finally
        {
            analysisGate.Release();
        }
    }

    private static async Task<SourceAudioPreview> FillAsync(TimelineAudioSource audio, SourceAudioPreview preview, VideoTime start,
        VideoTime end, VideoTime offset, CancellationToken token)
    {
        const int BLOCK = TimelineAudioSource.BLOCK_SAMPLES;
        const int BINS = TimelineAudioBlock.BINS;
        var width = preview.Minimum.Length;
        var firstSample = start * AudioMix.SAMPLE_RATE;
        var samplesPerPixel = (end * AudioMix.SAMPLE_RATE - firstSample) / width;
        // Convert absolute sample positions before subtracting track delay so rounding cannot shift a boundary back one sample.
        var offsetSample = Math.BitDecrement(offset * AudioMix.SAMPLE_RATE);
        long SampleAt(int x)
        {
            var position = Math.FusedMultiplyAdd(x, samplesPerPixel, firstSample);
            return checked((long)Math.Floor(Math.BitIncrement(position) - offsetSample));
        }

        // Below one analysis column, compute extrema from visible raw samples in both channels.
        var fine = samplesPerPixel < TimelineAudioBlock.HOP;
        var visibleEnd = Math.Min(audio.SampleCount, Math.Max(SampleAt(width), SampleAt(width - 1) + 1));
        var visibleCount = visibleEnd - Math.Max(0, SampleAt(0));
        if (visibleCount <= 0)
        {
            return preview;
        }
        float[]? raw = null;
        var rawStart = 0L;
        if (samplesPerPixel <= 1)
        {
            rawStart = SampleAt(0);
            raw = new float[checked((int)(SampleAt(width) - rawStart + 2) * 2)];
            audio.ReadSamples(rawStart, raw);
            preview = preview with { FirstSample = rawStart, Stereo = raw };
        }
        else if (fine)
        {
            raw = ArrayPool<float>.Shared.Rent(checked((int)Math.Min(BLOCK, visibleCount) * 2));
        }
        var loaded = -1;
        TimelineAudioBlock? wave = null;
        TimelineAudioBlock? spectrum = null;
        try
        {
            for (var x = 0; x < width; x++)
            {
                token.ThrowIfCancellationRequested();
                var first = SampleAt(x);
                var last = Math.Max(first + 1, SampleAt(x + 1));
                if (first >= 0 && last <= audio.SampleCount)
                {
                    preview.Minimum[x] = float.PositiveInfinity;
                    preview.Maximum[x] = float.NegativeInfinity;
                }
                last = Math.Min(last, audio.SampleCount);
                first = Math.Max(first, 0);
                while (first < last)
                {
                    var index = checked((int)(first / BLOCK));
                    var blockEnd = Math.Min(visibleEnd, (index + 1L) * BLOCK);
                    if (index != loaded)
                    {
                        if (raw == null)
                        {
                            wave = await audio.ReadAsync(index, false, token).ConfigureAwait(false);
                        }
                        else if (raw != preview.Stereo)
                        {
                            rawStart = first;
                            audio.ReadSamples(first, raw.AsSpan(0, (int)(blockEnd - first) * 2));
                        }
                        if (preview.Spectrum.Length > 0)
                        {
                            spectrum = await audio.ReadAsync(index, true, token).ConfigureAwait(false);
                        }
                        loaded = index;
                    }
                    var finish = Math.Min(blockEnd, last);
                    if (raw != null)
                    {
                        for (var i = (int)(first - rawStart) * 2; i < (int)(finish - rawStart) * 2; i++)
                        {
                            preview.Minimum[x] = Math.Min(preview.Minimum[x], raw[i]);
                            preview.Maximum[x] = Math.Max(preview.Maximum[x], raw[i]);
                        }
                    }
                    else
                    {
                        wave!.Accumulate(first, finish, ref preview.Minimum[x], ref preview.Maximum[x]);
                    }
                    spectrum?.Accumulate(first, finish, preview.Spectrum.AsSpan(x * BINS, BINS));
                    first = finish;
                }
            }
        }
        finally
        {
            if (raw != null && raw != preview.Stereo)
            {
                ArrayPool<float>.Shared.Return(raw);
            }
        }
        return preview;
    }
}
