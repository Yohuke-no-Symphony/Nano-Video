namespace NanoVideo.Media.Tests.Analysis;

public sealed class SpectrumReferenceFactAttribute : FactAttribute
{
    public SpectrumReferenceFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NANOVIDEO_SUITE_AUDIO")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NANOVIDEO_SUITE_FEATURES")))
        {
            Skip = "提供 NANOVIDEO_SUITE_AUDIO 与 NANOVIDEO_SUITE_FEATURES 后运行全曲对照。";
        }
    }
}
