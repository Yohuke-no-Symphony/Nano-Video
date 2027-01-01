namespace NanoVideo.Export.Tests;

internal sealed class GpuWorkerTheoryAttribute : TheoryAttribute
{
    internal const string BACKEND = "NANOVIDEO_TEST_GPU_BACKEND";

    public GpuWorkerTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BACKEND)))
        {
            Skip = $"Set {BACKEND} to videotoolbox, qsv, nvenc, amf or intel_mf on a matching hardware host.";
        }
    }
}
