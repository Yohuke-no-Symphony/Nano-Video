using System.Diagnostics;
using NanoVideo.Application.Projects;
using Xunit.Abstractions;

namespace NanoVideo.Application.Tests;

public sealed class AssetCopyTests(ITestOutputHelper output) : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-clone-");

    [Fact]
    public void SameVolumeCopyOwnsIndependentBytesIncludingUnalignedTail()
    {
        var source = Path.Combine(root.FullName, "原始素材.bin");
        var destination = Path.Combine(root.FullName, "项目副本.bin");
        var bytes = new byte[8 * 1024 * 1024 + 17];
        new Random(71).NextBytes(bytes);
        File.WriteAllBytes(source, bytes);
        var stopwatch = Stopwatch.StartNew();
        var cloned = AssetCopy.Create(source, destination);
        output.WriteLine($"same volume: cloned={cloned}, {bytes.Length} bytes, {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
        Assert.True(File.ReadAllBytes(destination).AsSpan().SequenceEqual(bytes));
        File.WriteAllBytes(source, [1]);
        Assert.True(File.ReadAllBytes(destination).AsSpan().SequenceEqual(bytes));
        File.WriteAllBytes(destination, [2]);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(source));
    }

    [Fact]
    public void CopyFromInstallationToTempWorksAcrossVolumes()
    {
        var source = typeof(AssetCopy).Assembly.Location;
        var destination = Path.Combine(root.FullName, "data.bin");
        var bytes = File.ReadAllBytes(source);
        var cloned = AssetCopy.Create(source, destination);
        output.WriteLine($"installation → temp: cloned={cloned}, {bytes.Length} bytes");
        Assert.True(File.ReadAllBytes(destination).AsSpan().SequenceEqual(bytes));
    }

    [Fact]
    public void CancelOrDestinationConflictNeverPublishesOrOverwrites()
    {
        var source = Path.Combine(root.FullName, "source.bin");
        var destination = Path.Combine(root.FullName, "destination.bin");
        File.WriteAllText(source, "new");
        Assert.ThrowsAny<OperationCanceledException>(() => AssetCopy.Create(source, destination, new(true)));
        Assert.False(File.Exists(destination));
        File.WriteAllText(destination, "keep");
        Assert.ThrowsAny<IOException>(() => AssetCopy.Create(source, destination));
        Assert.Equal("keep", File.ReadAllText(destination));
        Assert.Equal(2, root.GetFiles().Length);
    }

    public void Dispose() => root.Delete(true);
}
