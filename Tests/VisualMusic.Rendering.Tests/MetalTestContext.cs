using System.Runtime.InteropServices;
using SkiaSharp;

namespace VisualMusic.Rendering.Tests;

internal static class MetalTestContext
{
    private const string LIB_OBJC = "/usr/lib/libobjc.A.dylib";

    public static void Run(Action<GRContext, string> test)
    {
        var pool = objc_autoreleasePoolPush();
        var device = MTLCreateSystemDefaultDevice();
        nint queue = 0;
        try
        {
            Assert.NotEqual(0, device);
            queue = objc_msgSend(device, sel_registerName("newCommandQueue"));
            Assert.NotEqual(0, queue);
            using var backend = new GRMtlBackendContext { DeviceHandle = device, QueueHandle = queue };
            using var context = GRContext.CreateMetal(backend);
            Assert.NotNull(context);
            Assert.Equal(GRBackend.Metal, context.Backend);
            var name = objc_msgSend(device, sel_registerName("name"));
            var utf8 = objc_msgSend(name, sel_registerName("UTF8String"));
            test(context, Marshal.PtrToStringUTF8(utf8) ?? "Metal");
        }
        finally
        {
            objc_release(queue);
            objc_release(device);
            objc_autoreleasePoolPop(pool);
        }
    }

    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    private static extern nint MTLCreateSystemDefaultDevice();

    [DllImport(LIB_OBJC)]
    private static extern nint sel_registerName(string name);

    [DllImport(LIB_OBJC)]
    private static extern nint objc_msgSend(nint target, nint selector);

    [DllImport(LIB_OBJC)]
    private static extern void objc_release(nint value);

    [DllImport(LIB_OBJC)]
    private static extern nint objc_autoreleasePoolPush();

    [DllImport(LIB_OBJC)]
    private static extern void objc_autoreleasePoolPop(nint pool);
}
