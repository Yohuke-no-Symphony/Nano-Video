namespace NanoVideo.Core.Assets;

public sealed record AssetMediaInfo(double DurationSeconds, int Width, int Height, bool HasAudio, bool HasVideo,
    double FrameRate = 0, int SampleRate = 0, int Channels = 0);
