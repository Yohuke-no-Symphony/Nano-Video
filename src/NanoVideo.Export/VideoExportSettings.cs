using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Export;

/// <summary>Complete settings for one export, independent of the project file and frozen version.</summary>
public sealed record VideoExportSettings(VideoExportGeometry Geometry, FrameRate FrameRate, VideoRange Range)
{
    public VideoCodec Codec { get; init; }
    public VideoContainer Container { get; init; }
    public HardwareMode EncodeMode { get; init; }
    public HardwareMode DecodeMode { get; init; }
    public VideoRateControl RateControl { get; init; }
    public int Quality { get; init; } = 20;
    public int VideoBitrate { get; init; } = 8000000;
    public int Speed { get; init; } = 5;
    public bool Alpha { get; init; }
    public AudioExportMode Audio { get; init; } = AudioExportMode.CopyCompatible;
    public int AudioBitrate { get; init; } = 256000;

    public static VideoExportSettings From(ProjectDocument source) =>
        new(new(source.Width, source.Height), source.FrameRate, source.Range)
        {
            Codec = source.Export.Hevc ? VideoCodec.Hevc : VideoCodec.H264,
            EncodeMode = source.Export.EncodeMode,
            DecodeMode = source.Export.DecodeMode,
            Audio = source.Export.CopyCompatibleAudio ? AudioExportMode.CopyCompatible : AudioExportMode.Aac
        };

    public void Validate(string? path = null)
    {
        if (Geometry is not { Width: > 0, Height: > 0 } size || !Enum.IsDefined(size.Fit) ||
            size.Width % 2 != 0 || size.Height % 2 != 0 || (long)size.Width * size.Height > Array.MaxLength / 4 ||
            FrameRate is null || Range is null || !double.IsFinite(Range.Start) || Range.Start < 0 ||
            Range.End is { } end && (!double.IsFinite(end) || end <= Range.Start))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportInvalidDimensionsOrRange"));
        }
        var spec = VideoExportCapabilities.Get(Codec);
        if (!spec.Containers.Contains(Container) || !Enum.IsDefined(EncodeMode) || !Enum.IsDefined(DecodeMode) ||
            !Enum.IsDefined(RateControl) || !VideoExportCapabilities.AudioModes(Container).Contains(Audio) ||
            Alpha && !spec.ProRes || spec.ProRes && RateControl != VideoRateControl.Automatic ||
            EncodeMode == HardwareMode.Gpu && (!spec.Hardware || RateControl == VideoRateControl.Quality) ||
            path is not null && !Path.GetExtension(path).Equals(Container.Extension(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(LanguageCatalog.Get("Output.Incompatible"));
        }
        if (Speed is < 0 or > 8 ||
            RateControl == VideoRateControl.Quality && (Quality < spec.Minimum || Quality > spec.Maximum) ||
            (RateControl is VideoRateControl.Vbr or VideoRateControl.Cbr ||
             RateControl == VideoRateControl.Quality && Codec == VideoCodec.Vp8) && VideoBitrate is < 100000 or > 200000000 ||
            Audio is AudioExportMode.Aac or AudioExportMode.Opus && AudioBitrate is < 32000 or > 512000)
        {
            throw new InvalidDataException(LanguageCatalog.Get("Output.InvalidEncoding"));
        }
    }
}
