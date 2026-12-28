using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>时间线的导出格式和独立编解码策略。</summary>
[JsonConverter(typeof(ExportSettingsConverter))]
public sealed record ExportSettings(bool Hevc = false, HardwareMode EncodeMode = HardwareMode.Auto,
    bool CopyCompatibleAudio = true, HardwareMode DecodeMode = HardwareMode.Auto);
