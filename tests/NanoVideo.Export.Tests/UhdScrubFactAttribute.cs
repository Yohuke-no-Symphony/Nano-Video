namespace NanoVideo.Export.Tests;

internal sealed class UhdScrubFactAttribute : FactAttribute
{
    public UhdScrubFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_UHD_SCRUB") != "1")
        {
            Skip = "Set NANOVIDEO_TEST_UHD_SCRUB=1 on a GPU host with room for 2 GiB of feedback checkpoints.";
        }
    }
}
