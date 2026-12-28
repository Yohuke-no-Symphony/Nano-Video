using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Workbench;

internal sealed class ExportOptionsViewModel(ExportSettings settings)
{
    public int Codec { get; set; } = settings.Hevc ? 1 : 0;
    public int DecodeMode { get; set; } = (int)settings.DecodeMode;
    public int EncodeMode { get; set; } = (int)settings.EncodeMode;
    public bool CopyCompatibleAudio { get; set; } = settings.CopyCompatibleAudio;

    internal ExportSettings Build() =>
        new(Codec == 1, (HardwareMode)EncodeMode, CopyCompatibleAudio, (HardwareMode)DecodeMode);
}
