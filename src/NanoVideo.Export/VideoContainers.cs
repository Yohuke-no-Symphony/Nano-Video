namespace NanoVideo.Export;

public static class VideoContainers
{
    public static string Extension(this VideoContainer container) => container switch
    {
        VideoContainer.Mp4 => ".mp4",
        VideoContainer.Mkv => ".mkv",
        VideoContainer.WebM => ".webm",
        VideoContainer.Mov => ".mov",
        _ => throw new ArgumentOutOfRangeException(nameof(container))
    };

    public static bool IsVideo(string path) => Enum.GetValues<VideoContainer>()
        .Any(c => c.Extension().Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));
}
