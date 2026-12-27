namespace VisualMusic.Media.Tests.Analysis;

public sealed class SpectrumReferenceFactAttribute : FactAttribute
{
    public SpectrumReferenceFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VISUAL_MUSIC_SUITE_AUDIO")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VISUAL_MUSIC_SUITE_FEATURES")))
        {
            Skip = "提供 VISUAL_MUSIC_SUITE_AUDIO 与 VISUAL_MUSIC_SUITE_FEATURES 后运行全曲对照。";
        }
    }
}
