using System.Buffers;
using System.Runtime.InteropServices;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>时间线立体声混音。预览和导出按相同的绝对采样位置读取，分析仍直接使用各素材的单声道缓存。</summary>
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

    /// <summary>仅解码可听的音频片段。同一素材的多个片段共享一份可随机读取的 PCM。</summary>
    public static async Task<AudioMix> LoadAsync(ProjectDocument document, Func<ProjectAsset, string> resolve,
        CancellationToken token = default, AudioSourceCache? cache = null,
        IReadOnlyDictionary<Guid, MediaInfo>? metadata = null)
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
                            if (!info.HasAudio)
                            {
                                silent.Add(id);
                                continue;
                            }
                            offset = info.AudioOffsetSeconds;
                        }
                        var pcm = cache == null
                            ? await AudioSource.LoadPcmAsync(path, true, token).ConfigureAwait(false)
                            : await cache.LoadPcmAsync(path, true, token).ConfigureAwait(false);
                        source = (pcm, path, offset);
                        sources.Add(id, source);
                    }
                    voices.Add(new(clip, hierarchy, source.Pcm, asset.Kind == AssetKind.Audio ? source.Path : null, source.Offset));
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

    /// <summary>仅在单一原始音轨全长且未经编辑的情况下允许导出器尝试无损复制。</summary>
    public string? DirectSource(double start, double duration)
    {
        return start == 0 && voices.Length == 1 ? voices[0].DirectSource(duration) : null;
    }

    /// <summary>先叠加各段的时域采样，再计算能量、波形和频谱，保留相位抵消。</summary>
    public AudioAnalysis Analyze(double seconds, int bands)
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

    /// <summary>从指定的立体声采样帧开始写入交错的左右声道，片段之外填零。</summary>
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

    /// <summary>分块输出限定时间范围的 48 kHz 双声道浮点 PCM，不占用整段混音的内存。</summary>
    public async Task WriteAsync(Stream stream, double start, double duration, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(duration);
        var first = checked((long)Math.Round(start * SAMPLE_RATE));
        var count = checked((long)Math.Round(duration * SAMPLE_RATE));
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

    /// <summary>关闭混音缓存句柄，其他时间线的分析和混音不受影响。</summary>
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
