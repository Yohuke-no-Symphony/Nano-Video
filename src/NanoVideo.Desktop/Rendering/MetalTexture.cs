using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

// The texture outlives both Skia contexts. Presentation may finish reading it on the next submission.
internal sealed class MetalTexture : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string OBJC = "/usr/lib/libobjc.A.dylib";
    private const nuint BGRA8_UNORM = 80;
    private const nuint SHADER_READ = 1;
    private const nuint RENDER_TARGET = 4;
    private const nuint PRIVATE_STORAGE = 2;
    private readonly MetalTexturePool pool;
    private int references = 1;
    internal const GRSurfaceOrigin ORIGIN = GRSurfaceOrigin.BottomLeft;

    internal MetalTexture(MetalTexturePool pool, SKSizeI size) : base(true)
    {
        this.pool = pool;
        Size = size;
        var descriptor = Describe(Class("MTLTextureDescriptor"),
            Selector("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
            BGRA8_UNORM, (nuint)size.Width, (nuint)size.Height, false);
        Set(descriptor, Selector("setUsage:"), SHADER_READ | RENDER_TARGET);
        Set(descriptor, Selector("setStorageMode:"), PRIVATE_STORAGE);
        SetHandle(Send(Device, Selector("newTextureWithDescriptor:"), descriptor));
    }

    internal nint Device => pool.Device;
    internal SKSizeI Size { get; }

    internal GRBackendTexture Backend() => new(Size.Width, Size.Height, false, new GRMtlTextureInfo(handle));

    internal void RetainReference() => Interlocked.Increment(ref references);

    internal void ReleaseReference()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
            pool.Return(this);
        }
    }

    internal SKImage? Borrow(GRContext context)
    {
        using var backend = Backend();
        // GPU reads can outlive SKImage.Dispose. Each import owns a reference until Skia releases it.
        RetainReference();
        return SKImage.FromTexture(context, backend, ORIGIN, SKColorType.Bgra8888, SKAlphaType.Premul,
            null, static state => ((MetalTexture)state).ReleaseReference(), this);
    }

    protected override bool ReleaseHandle()
    {
        Release(handle);
        return true;
    }

    internal static nint CreateQueue(nint device) => Send(device, Selector("newCommandQueue"));

    [DllImport(OBJC, EntryPoint = "objc_retain")]
    internal static extern nint Retain(nint value);
    [DllImport(OBJC, EntryPoint = "objc_release")]
    internal static extern void Release(nint value);
    [DllImport(OBJC, EntryPoint = "objc_autoreleasePoolPush")]
    internal static extern nint PushPool();
    [DllImport(OBJC, EntryPoint = "objc_autoreleasePoolPop")]
    internal static extern void PopPool(nint pool);
    [DllImport(OBJC, EntryPoint = "objc_lookUpClass")]
    private static extern nint Class(string name);
    [DllImport(OBJC, EntryPoint = "sel_registerName")]
    private static extern nint Selector(string name);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint target, nint selector);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint target, nint selector, nint value);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern void Set(nint target, nint selector, nuint value);
    [DllImport(OBJC, EntryPoint = "objc_msgSend")]
    private static extern nint Describe(nint target, nint selector, nuint format, nuint width, nuint height,
        [MarshalAs(UnmanagedType.I1)] bool mipmapped);
}
