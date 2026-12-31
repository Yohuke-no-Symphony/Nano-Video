using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

public sealed record FrameContext(long FrameIndex, FrameRate FrameRate)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public FrameMaterials Materials => new();
    [System.Text.Json.Serialization.JsonIgnore]
    public AssetReader AssetDatabase { get; internal init; } = AssetReader.Empty;
    internal Action<Guid>? Ping { get; init; }

    /// <summary>Requests an asset highlight in interactive preview. History playback and offline rendering leave the workbench unchanged.</summary>
    public void PingObject(Guid id) => Ping?.Invoke(id);

    public BlackboardSnapshot Blackboard { get; init; } = BlackboardSnapshot.Empty;
    public FrameChapter Chapter { get; init; } = new(-1, "", 0, 0);
    public FrameAnchor Anchor { get; init; } = new(.5f, .5f);
    public double ClipSeconds { get; init; }
    public double ClipSourceSeconds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TextTimingSnapshot? Text { get; init; }
    public int CanvasWidth { get; init; }
    public int CanvasHeight { get; init; }

    public double? AnimationSeconds { get; init; }
    public double? LocalSeconds { get; init; }
    public double? MediaSeconds { get; init; }
    public double TimelineSeconds => LocalSeconds ?? TimeSeconds;
    public double SourceSeconds => MediaSeconds ?? TimeSeconds;
    public double TimelineProgress { get; init; }
    public double SourceProgress { get; init; }

    public double TimeSeconds => AnimationSeconds ?? FrameIndex * (double)FrameRate.Denominator / FrameRate.Numerator;

    public double EndSeconds => AnimationSeconds.HasValue
        ? TimeSeconds + (double)FrameRate.Denominator / FrameRate.Numerator
        : (FrameIndex + 1d) * FrameRate.Denominator / FrameRate.Numerator;

    public double RandomValue(int seed, int stream = 0)
    {
        var index = unchecked((int)(FrameIndex ^ (FrameIndex >> 32)));
        var key = unchecked((seed * 397 ^ index) * 397 ^ stream);
        return new Random(key).NextDouble();
    }

    public long SampleIndex(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        return checked((long)((Int128)FrameIndex * FrameRate.Denominator * sampleRate / FrameRate.Numerator));
    }
}
