namespace NanoVideo.Rendering.Tests;

public sealed class MetalFactAttribute : FactAttribute
{
    public MetalFactAttribute()
    {
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("NANOVIDEO_TEST_METAL") != "1")
        {
            Skip = "在带 GPU 的 Mac 上设置 NANOVIDEO_TEST_METAL=1，独立运行 Metal 验收。";
        }
    }
}
