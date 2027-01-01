using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed class ShaderBatch : IDisposable
{
    private readonly ShaderStorage history;
    private GpuRenderSession? session;
    private List<SKImage>? inputs;
    private SKImage? output;
    private long sampledBytes;
    private long readbackBytes;
    private string? fallback;

    internal ShaderBatch(ShaderStorage storage, int mode)
    {
        history = storage;
        Handle = ShaderNative.BeginFrame(storage, mode);
        if (Handle == 0)
        {
            throw new OutOfMemoryException();
        }
    }

    internal nint Handle { get; }
    internal bool HasOutput => output is not null;

    internal void Connect(ShaderBackend backend)
    {
        if (backend != ShaderBackend.Gpu || GpuRenderSession.Current is not { } current)
        {
            return;
        }
        if (ShaderNative.HasTextureSharing && ShaderNative.ShareDevice(Handle, ShaderNative.Driver(backend), current.Device) != 0)
        {
            session = current;
        }
        else
        {
            fallback = "Vulkan device does not share textures with the compositor";
        }
    }

    internal bool TrySample(int pass, string name, SKImage image)
    {
        ObjectDisposedException.ThrowIf(image.Handle == 0, image);
        if (!image.IsTextureBacked)
        {
            return false;
        }
        if (session is not null && image.AlphaType is SKAlphaType.Opaque or SKAlphaType.Premul &&
            Share(pass, name, session.GetTexture(image), image.Info.WithColorType(session.GetTextureColor(image))))
        {
            // The native command buffer borrows the texture until the batch's fence signals.
            (inputs ??= []).Add(image);
            sampledBytes += (long)image.Info.RowBytes * image.Height;
            return true;
        }
        readbackBytes += (long)image.Info.RowBytes * image.Height;
        fallback ??= "Shader input texture cannot be shared";
        return false;
    }

    internal void PrepareOutput(int pass, SKImageInfo target)
    {
        if (session is null)
        {
            return;
        }
        // Never downcast unsupported floating-point targets. A missing exact
        // match leaves the native readback path active at the original precision.
        var image = session.CreateTextureImage(target, out var texture);
        if (image is not null)
        {
            try
            {
                if (session.GetTextureColor(image) == target.ColorType && Share(pass, "", texture, target))
                {
                    output = image;
                    return;
                }
            }
            finally
            {
                if (output is null)
                {
                    image.Dispose();
                }
            }
        }
        fallback ??= $"Shader output texture cannot be shared ({target.ColorType})";
    }

    private bool Share(int pass, string name, nint texture, SKImageInfo info)
    {
        var format = info.ColorType switch
        {
            SKColorType.Rgba8888 => 0,
            SKColorType.RgbaF32 => 1,
            SKColorType.Bgra8888 => 2,
            _ => -1
        };
        if (texture == 0 || format < 0)
        {
            return false;
        }
        if (ShaderNative.ShareTexture(Handle, pass, name, texture, info.Width, info.Height, format) != 0)
        {
            return true;
        }
        fallback ??= ShaderNative.Error(history);
        return false;
    }

    internal void IncludeTransfers(ShaderTransfers? transfers)
    {
        if (transfers is not null)
        {
            transfers.SharedInputBytes += sampledBytes;
            transfers.TextureReadback(readbackBytes);
            transfers.TextureFallbackReason ??= fallback;
            if (output is not null)
            {
                transfers.SharedOutputBytes += (long)output.Info.RowBytes * output.Height;
            }
        }
    }

    internal SKImage? TakeOutput()
    {
        var result = output;
        output = null;
        return result;
    }

    public void Dispose()
    {
        ShaderNative.EndFrame(Handle);
        GC.KeepAlive(history);
        GC.KeepAlive(inputs);
        output?.Dispose();
    }
}
