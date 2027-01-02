using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SkiaSharp;
using static NanoVideo.Rendering.AngleNative;

namespace NanoVideo.Rendering;

[SupportedOSPlatform("windows")]
internal sealed class AngleRenderDevice : GpuDevice
{
    private const int D3D11_DEVICE = 0x33A1;
    private const int PLATFORM_DEVICE = 0x313F;
    private const int EGL_DEVICE = 0x322C;
    private const int EGL_NONE = 0x3038;
    private const int D3D11_TEXTURE = 0x3484;
    private const int TEXTURE_2D = 0x0DE1;
    private readonly ConcurrentQueue<uint> retired = new();
    private readonly nint eglDevice;
    private readonly nint display;
    private readonly nint context;
    private (nint Display, nint Draw, nint Read, nint Context) previous;

    internal AngleRenderDevice()
    {
        var vendor = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_GPU_BACKEND") switch
        {
            "qsv" or "intel_mf" => 0x8086u,
            "nvenc" => 0x10deu,
            "amf" => 0x1002u,
            _ => 0u
        };
        Device = nv_d3d_device(vendor, out var selected, out var id, out var luid);
        if (Device == 0)
        {
            throw new NotSupportedException("D3D11 video device unavailable");
        }
        try
        {
            Adapter = $"D3D11 {selected:x4}:{id:x4} LUID {luid:x16}";
            if (selected != 0x8086 && Environment.GetEnvironmentVariable("NANOVIDEO_GPU_PIPELINE") != "1")
            {
                throw new NotSupportedException($"{Adapter} requires opt-in until hardware validation");
            }
            eglDevice = eglCreateDeviceANGLE(D3D11_DEVICE, Device, 0);
            display = eglDevice == 0 ? 0 : eglGetPlatformDisplayEXT(PLATFORM_DEVICE, eglDevice, 0);
            if (display == 0 || eglInitialize(display, out _, out _) == 0 ||
                eglChooseConfig(display, [0x3033, 1, 0x3040, 4, EGL_NONE], out var config, 1, out var found) == 0 || found == 0)
            {
                throw new NotSupportedException($"ANGLE D3D11 display unavailable (0x{eglGetError():x})");
            }
            context = eglCreateContext(display, config, 0, [0x3098, 3, EGL_NONE]);
            Enter();
            try
            {
                using var gl = GRGlInterface.CreateGles(eglGetProcAddress);
                Context = gl is null ? null! : GRContext.CreateGl(gl, new GRContextOptions { AvoidStencilBuffers = true });
            }
            finally
            {
                Leave();
            }
            if (Context is null)
            {
                throw new NotSupportedException("Skia GLES context unavailable");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal override void Enter()
    {
        if (!TryEnter())
        {
            throw new InvalidOperationException($"ANGLE context unavailable (0x{eglGetError():x})");
        }
        Drain();
    }

    private bool TryEnter()
    {
        // A zoomed replay or software mirror can temporarily borrow the window's render thread.
        var current = eglGetCurrentContext();
        previous = current == 0 ? default :
            (eglGetCurrentDisplay(), eglGetCurrentSurface(0x3059), eglGetCurrentSurface(0x305A), current);
        return context != 0 && eglMakeCurrent(display, 0, 0, context) != 0;
    }

    private void Drain()
    {
        while (retired.TryDequeue(out var texture))
        {
            glDeleteTextures(1, ref texture);
        }
    }

    internal override void Leave()
    {
        Drain();
        eglMakeCurrent(previous.Context == 0 ? display : previous.Display, previous.Draw, previous.Read, previous.Context);
        previous = default;
    }

    internal override nint Allocate(SKImageInfo info)
    {
        var format = info.ColorType switch
        {
            SKColorType.Bgra8888 => 87,
            SKColorType.Rgba8888 => 28,
            SKColorType.RgbaF32 => 2,
            _ => 0
        };
        return format == 0 ? 0 : nv_d3d_texture(Device, info.Width, info.Height, format);
    }

    // ANGLE exposes logical RGBA texels for both DXGI byte layouts.
    internal override SKColorType Color(SKColorType type) => type == SKColorType.Bgra8888 ? SKColorType.Rgba8888 : type;

    internal override GRBackendTexture? Bind(nint texture, SKImageInfo info, out Action? detach)
    {
        var result = Import(display, Context, texture, info, out var id);
        detach = result is null ? null : () => retired.Enqueue(id);
        return result;
    }

    private static GRBackendTexture? Import(nint display, GRContext context, nint texture, SKImageInfo info, out uint id)
    {
        id = 0;
        var image = eglCreateImageKHR(display, 0, D3D11_TEXTURE, texture, [0x30D2, 1, EGL_NONE]);
        if (image == 0)
        {
            return null;
        }
        try
        {
            glGenTextures(1, out id);
            glBindTexture(TEXTURE_2D, id);
            glEGLImageTargetTexture2DOES(TEXTURE_2D, image);
            glBindTexture(TEXTURE_2D, 0);
            context.ResetContext();
            if (glGetError() != 0)
            {
                glDeleteTextures(1, ref id);
                return null;
            }
            var format = info.ColorType == SKColorType.RgbaF32 ? 0x8814u : 0x8058u;
            return new(info.Width, info.Height, false, new GRGlTextureInfo(TEXTURE_2D, id, format));
        }
        finally
        {
            eglDestroyImageKHR(display, image);
        }
    }

    internal static SKImage? Borrow(GRContext context, GpuTexture frame)
    {
        var display = eglGetCurrentDisplay();
        if (display == 0 || eglQueryDisplayAttribEXT(display, EGL_DEVICE, out var adapter) == 0 ||
            eglQueryDeviceAttribEXT(adapter, D3D11_DEVICE, out var device) == 0 || device == 0)
        {
            return null;
        }
        var imported = nv_d3d_import(device, frame.Texture);
        if (imported == 0)
        {
            return null;
        }
        try
        {
            using var binding = Import(display, context, imported, frame.Info, out var id);
            if (binding is null)
            {
                return null;
            }
            frame.RetainForWindow();
            return SKImage.FromTexture(context, binding, GRSurfaceOrigin.TopLeft, SKColorType.Rgba8888,
                frame.Info.AlphaType, null, _ =>
                {
                    glDeleteTextures(1, ref id);
                    frame.ReleaseWindow();
                }, frame);
        }
        finally
        {
            Marshal.Release(imported);
        }
    }

    internal override void Release(nint texture) => Marshal.Release(texture);

    public override void Dispose()
    {
        if (context != 0)
        {
            if (TryEnter())
            {
                Context?.Dispose();
                Leave();
            }
            else
            {
                Context?.AbandonContext();
                Context?.Dispose();
            }
            eglDestroyContext(display, context);
        }
        if (display != 0)
        {
            eglTerminate(display);
        }
        if (eglDevice != 0)
        {
            eglReleaseDeviceANGLE(eglDevice);
        }
        Release(Device);
        Device = 0;
    }
}
