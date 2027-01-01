using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media.Tests;

public sealed class GpuEncoderInteropTests
{
    [Theory]
    [InlineData(HardwareMode.Auto)]
    [InlineData(HardwareMode.Gpu)]
    public void MissingDeviceNeverOpensAPixelEncoder(HardwareMode mode)
    {
        using var fixture = new AudioFixture();
        var path = Path.Combine(fixture.DirectoryPath, "direct.nut");
        Assert.Throws<InvalidDataException>(() =>
            VideoEncoderHandle.OpenGpu(path, 128, 72, 60, 1, false, (int)mode, 0));
        Assert.False(File.Exists(path));
        using var fallback = VideoEncoderHandle.Open(path, 128, 72, 60, 1, false, (int)HardwareMode.Cpu);
        Assert.Equal("libx264", fallback.Backend);
    }

    [Fact]
    public void PixelEncoderRejectsTextureInputAndHonorsCancellation()
    {
        using var fixture = new AudioFixture();
        var path = Path.Combine(fixture.DirectoryPath, "pixels.nut");
        using var encoder = VideoEncoderHandle.Open(path, 128, 72, 60, 1, false, (int)HardwareMode.Cpu);
        Assert.Throws<InvalidDataException>(() => encoder.WriteGpu(0, 0));
        encoder.Cancel();
        Assert.Throws<OperationCanceledException>(() => encoder.WriteGpu(0, 0));
    }
}
