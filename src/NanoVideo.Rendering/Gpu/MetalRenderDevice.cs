using System.Runtime.InteropServices;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed class MetalRenderDevice : GpuDevice
{
    private const string OBJC = "/usr/lib/libobjc.A.dylib";
    private const string METAL = "/System/Library/Frameworks/Metal.framework/Metal";
    private nint queue;
    private nint pool;
    internal override nint SubmissionQueue => queue;

    internal MetalRenderDevice()
    {
        Device = MTLCreateSystemDefaultDevice();
        if (Device == 0)
        {
            throw new NotSupportedException("Metal device unavailable");
        }
        Enter();
        try
        {
            Adapter = $"Metal registryID {Send(Device, Selector("registryID")):x16}";
            queue = Send(Device, Selector("newCommandQueue"));
            if (queue == 0)
            {
                throw new NotSupportedException("Metal queue unavailable");
            }
            using var backend = new GRMtlBackendContext { DeviceHandle = Device, QueueHandle = queue };
            Context = GRContext.CreateMetal(backend, new GRContextOptions { AvoidStencilBuffers = true })
                ?? throw new NotSupportedException("Skia Metal context unavailable");
        }
        catch
        {
            Release(queue);
            Release(Device);
            throw;
        }
        finally
        {
            Leave();
        }
    }

    internal override void Enter() => pool = objc_autoreleasePoolPush();
    internal override void Leave() => objc_autoreleasePoolPop(pool);

    internal override nint Allocate(SKImageInfo info)
    {
        nuint format = info.ColorType switch
        {
            SKColorType.Rgba8888 => 70,
            SKColorType.Bgra8888 => 80,
            _ => 0
        };
        if (format == 0)
        {
            return 0;
        }
        var descriptor = Describe(Class("MTLTextureDescriptor"),
            Selector("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
            format, (nuint)info.Width, (nuint)info.Height, false);
        Set(descriptor, Selector("setUsage:"), 1 | 2 | 4);
        Set(descriptor, Selector("setStorageMode:"), 2);
        return Send(Device, Selector("newTextureWithDescriptor:"), descriptor);
    }

    internal override GRBackendTexture? Bind(nint texture, SKImageInfo info, out Action? detach)
    {
        detach = null;
        return info.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888 ? Backend(texture, info) : null;
    }

    internal static GRBackendTexture Backend(nint texture, SKImageInfo info) =>
        new(info.Width, info.Height, false, new GRMtlTextureInfo(texture));

    internal override void Release(nint texture) => objc_release(texture);

    public override void Dispose()
    {
        Context.Dispose();
        Release(queue);
        Release(Device);
        Device = 0;
    }

    [DllImport(METAL)]
    private static extern nint MTLCreateSystemDefaultDevice();
    [DllImport(OBJC)]
    private static extern void objc_release(nint value);
    [DllImport(OBJC)]
    private static extern nint objc_autoreleasePoolPush();
    [DllImport(OBJC)]
    private static extern void objc_autoreleasePoolPop(nint pool);
    [DllImport(OBJC, EntryPoint = "objc_lookUpClass")]
    private static extern nint Class(string name);
    [DllImport(OBJC, EntryPoint = "sel_registerName")]
    private static extern nint Selector(string name);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint target, nint selector, nint value = 0);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void Set(nint target, nint selector, nuint value);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Describe(nint target, nint selector, nuint format, nuint width, nuint height,
        [MarshalAs(UnmanagedType.I1)] bool mipmapped);
}
