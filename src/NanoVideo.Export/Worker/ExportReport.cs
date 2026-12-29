namespace NanoVideo.Export.Worker;

public sealed record ExportReport(int Width, int Height, long FrameCount, double DurationSeconds, bool HasAudio,
    string Codec, long? FrameIndex = null);
