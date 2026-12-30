using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>Timeline export format and independent codec policies.</summary>
[JsonConverter(typeof(ExportSettingsConverter))]
public sealed record ExportSettings(bool Hevc = false, HardwareMode EncodeMode = HardwareMode.Auto,
    bool CopyCompatibleAudio = true, HardwareMode DecodeMode = HardwareMode.Auto);
