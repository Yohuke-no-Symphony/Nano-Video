namespace NanoVideo.Media.Tests;

internal sealed class AudioDeviceFactAttribute : FactAttribute
{
    public AudioDeviceFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_AUDIO_DEVICE") != "1")
        {
            Skip = "设置 NANOVIDEO_TEST_AUDIO_DEVICE=1 后使用系统默认输出设备验证静音时钟。";
        }
    }
}
