namespace NanoVideo.Export.Tests;

internal sealed class LocalCaseFactAttribute : FactAttribute
{
    internal const string PROJECT = "NANOVIDEO_TRUSTED_CASE";
    internal const string ORIGINAL = "NANOVIDEO_TRUSTED_CASE_BASELINE";

    public LocalCaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PROJECT)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ORIGINAL)))
        {
            Skip = $"Set {ORIGINAL} and {PROJECT} to two reviewed, trusted local project files.";
        }
    }
}
