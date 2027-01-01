namespace NanoVideo.Rendering.Tests;

public sealed class GpuTextureFactAttribute : FactAttribute
{
    public GpuTextureFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_GPU_TEXTURES") != "1" &&
            !(OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("NANOVIDEO_TEST_METAL") == "1"))
        {
            Skip = "设置 NANOVIDEO_TEST_GPU_TEXTURES=1 验证硬件材质纹理互通。";
        }
    }
}
