namespace NanoVideo.Media.Tests.Analysis;

public sealed class SpectrumReferenceFactAttribute : FactAttribute
{
    public SpectrumReferenceFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NANOVIDEO_SPECTRUM_AUDIO")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NANOVIDEO_SPECTRUM_FEATURES")))
        {
            Skip = "提供 NANOVIDEO_SPECTRUM_AUDIO 与 NANOVIDEO_SPECTRUM_FEATURES 后运行全曲对照。";
        }
    }
}
