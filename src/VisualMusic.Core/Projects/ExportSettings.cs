namespace VisualMusic.Core.Projects;

public sealed record ExportSettings(bool Hevc = false, bool PreferHardware = false, bool CopyCompatibleAudio = true);
