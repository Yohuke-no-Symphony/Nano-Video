using System.Buffers;
using System.Runtime.InteropServices;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Stereo timeline mix. Preview and export read the same absolute sample positions. Analysis uses each asset's mono cache.</summary>
public sealed class AudioMix : IDisposable
{
    public const int SAMPLE_RATE = AudioDecoder.SAMPLE_RATE;
    private const int BLOCK_FRAMES = 4096;
    private readonly MixVoice[] voices;
    private readonly FileStream[] streams;
    private readonly object gate = new();
    private bool disposed;

    private AudioMix(MixVoice[] voices, FileStream[] streams)
    {
        this.voices = voices;
        this.streams = streams;
    }

    public static AudioMix Silent { get; } = new([], []);
    public bool HasAudio => voices.Length > 0;

    /// <summary>Decode only audible clips. Clips from the same source share random-access PCM.</summary>
    public static async Task<AudioMix> LoadAsync(ProjectDocument document, Func<ProjectAsset, string> resolve,
        CancellationToken token = default, AudioSourceCache? cache = null,
        IReadOnlyDictionary<Guid, MediaInfo>? metadata = null, IReadOnlyDictionary<Guid, AudioSource>? tracks = null)
    {
        token.ThrowIfCancellationRequested();
        var assets = document.Assets.ToDictionary(asset => asset.Id);
        var sources = new Dictionary<Guid, (FileStream Pcm, string Path, double Offset)>();
        var silent = new HashSet<Guid>();
        var voices = new List<MixVoice>();
        try
        {
            foreach (var track in document.Sequence.AudibleTracks())
            {
                var hierarchy = document.Sequence.Hierarchy(track).ToArray();
                foreach (var clip in track.Clips.Where(c => c.HasSound && c.Kind != ClipKind.Composition && !c.Muted && c.Duration > 0))
                {
                    token.ThrowIfCancellationRequested();
                    if (clip.AssetId is not { } id || !assets.TryGetValue(id, out var asset) ||
                        asset.Kind is not (AssetKind.Audio or AssetKind.Video))
                    {
                        throw new InvalidDataException(LanguageCatalog.Format("MediaClipAudioMissing", clip.Name));
                    }
                    if (silent.Contains(id))
                    {
                        continue;
                    }
                    if (!sources.TryGetValue(id, out var source))
                    {
                        var path = Path.GetFullPath(resolve(asset));
                        var offset = 0d;
                        if (asset.Kind == AssetKind.Video)
                        {
                            var info = metadata?.GetValueOrDefault(id) ?? await MediaProbe.ReadAsync(path, token).ConfigureAwait(false);
                            if (!info.HasAudio || asset.ImportSettings?.VideoAudio == false)
                            {
                                silent.Add(id);
                                continue;
                            }
                            offset = info.AudioOffsetSeconds;
                        }
                        var pcm = cache is null
                            ? await AudioSource.LoadPcmAsync(path, true, token, asset.ImportSettings).ConfigureAwait(false)
                            : tracks?.GetValueOrDefault(id)?.ContentHash is { } hash
                                ? await cache.LoadStereoAsync(path, hash, token, asset.ImportSettings).ConfigureAwait(false)
                                : await cache.LoadPcmAsync(path, true, token, asset.ImportSettings).ConfigureAwait(false);
                        source = (pcm, path, offset);
                        sources.Add(id, source);
                    }
                    voices.Add(new(clip, hierarchy, source.Pcm, asset.Kind == AssetKind.Audio &&
                        asset.ImportSettings?.ProcessesAudio != true ? source.Path : null, source.Offset));
                }
            }
            return voices.Count == 0 ? Silent : new([.. voices], [.. sources.Values.Select(s => s.Pcm)]);
        }
        catch
        {
            foreach (var source in sources.Values)
            {
                await source.Pcm.DisposeAsync().ConfigureAwait(false);
            }
            throw;
        }
    }

    public static async Task<AudioMix> AuditionAsync(string directory, ProjectAsset asset, string path,
        double duration, double offset, CancellationToken token)
    {
        var cache = new AudioSourceCache(ProjectCache.Resolve(directory, ProjectCache.AUDIO));
        var pcm = await cache.LoadPcmAsync(path, true, token, asset.ImportSettings).ConfigureAwait(false);
        var clip = new Clip(Guid.NewGuid(), asset.Name, ClipKind.Audio, 0, duration) { AssetId = asset.Id };
        return new([new MixVoice(clip, [], pcm, null, offset)], [pcm]);
    }

    /// <summary>Allow stream copying only for one complete, unedited source track.</summary>
    public string? DirectSource(VideoTime start, VideoTime duration)
    {
        return start == 0 && voices.Length == 1 ? voices[0].DirectSource(duration) : null;
    }

    /// <summary>Mix samples in the time domain before computing energy, waveform and spectrum to preserve phase cancellation.</summary>
    public AudioAnalysis Analyze(VideoTime seconds, int bands)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bands);
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        if (!HasAudio || seconds < 0)
        {
            return AudioAnalysis.Silence(bands);
        }
        Span<float> samples = stackalloc float[AudioAnalyzer.WINDOW_SIZE];
        Span<float> stereo = stackalloc float[samples.Length * 2];
        var first = (long)Math.Round(seconds * SAMPLE_RATE) - samples.Length / 2;
        var skip = (int)Math.Max(0, -first);
        samples[..skip].Clear();
        Read(Math.Max(first, 0), stereo[(skip * 2)..]);
        for (var i = skip; i < samples.Length; i++)
        {
            samples[i] = .5f * (stereo[i * 2] + stereo[i * 2 + 1]);
        }
        return AudioAnalyzer.Analyze(samples, bands);
    }

    /// <summary>Write interleaved stereo from the requested sample frame and fill positions outside clips with silence.</summary>
    public void Read(long firstSample, Span<float> stereo)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstSample);
        if (stereo.Length % 2 != 0)
        {
            throw new ArgumentException(LanguageCatalog.Get("MediaStereoFramesRequired"), nameof(stereo));
        }
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            stereo.Clear();
            if (!HasAudio)
            {
                return;
            }
            var buffer = ArrayPool<float>.Shared.Rent((BLOCK_FRAMES + 1) * 2);
            try
            {
                foreach (var voice in voices)
                {
                    voice.Add(firstSample, stereo, buffer);
                }
                foreach (ref var sample in stereo)
                {
                    sample = float.IsFinite(sample) ? Math.Clamp(sample, -1, 1) : 0;
                }
            }
            finally
            {
                ArrayPool<float>.Shared.Return(buffer);
            }
        }
    }

    /// <summary>Stream the requested range as blocks of 48 kHz stereo float PCM without buffering the whole mix.</summary>
    public async Task WriteAsync(Stream stream, VideoTime start, VideoTime duration, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start.TotalSeconds, nameof(start));
        ArgumentOutOfRangeException.ThrowIfNegative(duration.TotalSeconds, nameof(duration));
        var first = checked((long)Math.Round(start.TotalSamples(SAMPLE_RATE)));
        var count = checked((long)Math.Round(duration.TotalSamples(SAMPLE_RATE)));
        var bytes = ArrayPool<byte>.Shared.Rent(BLOCK_FRAMES * 2 * sizeof(float));
        try
        {
            while (count > 0)
            {
                token.ThrowIfCancellationRequested();
                var frames = (int)Math.Min(count, BLOCK_FRAMES);
                var block = bytes.AsMemory(0, frames * 2 * sizeof(float));
                Read(first, MemoryMarshal.Cast<byte, float>(block.Span));
                await stream.WriteAsync(block, token).ConfigureAwait(false);
                first += frames;
                count -= frames;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bytes);
        }
    }

    /// <summary>Close this mix's cache handles without disturbing other timelines.</summary>
    public void Dispose()
    {
        if (this == Silent)
        {
            return;
        }
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            foreach (var stream in streams)
            {
                stream.Dispose();
            }
        }
    }
}
