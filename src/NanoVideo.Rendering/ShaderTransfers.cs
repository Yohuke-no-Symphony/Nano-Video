namespace NanoVideo.Rendering;

/// <summary>Per-request image transfer totals. CPU preparation and fence waits are wall times, not device timestamps.</summary>
public sealed class ShaderTransfers
{
    public long UploadedBytes { get; private set; }
    public long ReusedBytes { get; private set; }
    public long ReadbackBytes { get; private set; }
    public TimeSpan UploadPreparation { get; private set; }
    public TimeSpan FenceWait { get; private set; }

    public void Include(ShaderTransfers other)
    {
        UploadedBytes += other.UploadedBytes;
        ReusedBytes += other.ReusedBytes;
        ReadbackBytes += other.ReadbackBytes;
        UploadPreparation += other.UploadPreparation;
        FenceWait += other.FenceWait;
    }

    internal void Include(ShaderImage image)
    {
        if (ShaderNative.HasTransfers)
        {
            ShaderNative.Transfers(image, out var sample);
            Include(sample);
        }
    }

    internal void Include(nint batch)
    {
        if (ShaderNative.HasTransfers)
        {
            ShaderNative.BatchTransfers(batch, out var sample);
            Include(sample);
        }
    }

    private void Include(ShaderTransferSample sample)
    {
        UploadedBytes += sample.Uploaded;
        ReusedBytes += sample.Reused;
        ReadbackBytes += sample.Readback;
        UploadPreparation += TimeSpan.FromTicks(sample.UploadNanoseconds / 100);
        FenceWait += TimeSpan.FromTicks(sample.WaitNanoseconds / 100);
    }
}
