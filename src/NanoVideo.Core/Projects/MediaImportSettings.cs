using System.Text.Json.Serialization;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

/// <summary>Non-destructive import settings. Sizes are in pixels and zero preserves the original image.</summary>
public sealed record MediaImportSettings
{
    public int MaxImageSize { get; init; }
    public ImageFilter Filter { get; init; } = ImageFilter.HighQuality;
    public bool Mipmaps { get; init; } = true;
    public ImageAlpha Alpha { get; init; }
    public bool BleedTransparentEdges { get; init; }
    public PreviewPrecision Precision { get; init; }
    public AudioChannels Channels { get; init; }
    public ResampleQuality Resampling { get; init; }
    public double GainDb { get; init; }
    public bool NormalizePeak { get; init; }
    public bool Preload { get; init; } = true;
    public bool VideoProxy { get; init; }
    public int ProxySize { get; init; } = 720;
    public int ProxyQuality { get; init; } = 85;
    public bool VideoAudio { get; init; } = true;
    public int MidiTrack { get; init; } = -1;
    public int MidiChannel { get; init; }
    public int Transpose { get; init; }
    public double VelocityScale { get; init; } = 1;

    [JsonIgnore]
    public bool ProcessesAudio => Channels != AudioChannels.Stereo || GainDb != 0 ||
        NormalizePeak || Resampling != ResampleQuality.Standard;

    public void Validate()
    {
        if (!Enum.IsDefined(Filter) || !Enum.IsDefined(Alpha) || !Enum.IsDefined(Precision) ||
            !Enum.IsDefined(Channels) || !Enum.IsDefined(Resampling) || MaxImageSize < 0 ||
            ProxySize <= 0 || ProxyQuality is < 1 or > 100 || !double.IsFinite(GainDb) ||
            Math.Pow(10, GainDb / 20) > float.MaxValue || MidiTrack < -1 || MidiChannel is < 0 or > 16 ||
            Transpose is < -127 or > 127 || !double.IsFinite(VelocityScale) || VelocityScale < 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("MediaImportSettingsInvalid"));
        }
    }
}
