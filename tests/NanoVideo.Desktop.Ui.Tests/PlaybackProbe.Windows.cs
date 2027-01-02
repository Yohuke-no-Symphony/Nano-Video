using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    [DllImport("nanovideo_rendering")]
    private static extern void nv_d3d11_output_counts(out ulong passes, out ulong shared, out ulong terminal, out ulong direct);

    [DllImport("nanovideo_rendering")]
    private static extern int nv_d3d_virtual_displays();

    [DllImport("nanovideo_rendering")]
    private static extern void nv_d3d_import_counts(out ulong opened, out ulong reused, out ulong live);

    [DllImport("nanovideo_rendering")]
    private static extern nint nv_d3d_device(uint vendor, out uint selected, out uint device, out ulong luid);

    [DllImport("nanovideo_rendering")]
    private static extern nint nv_d3d_texture(nint device, int width, int height, int format);

    [DllImport("nanovideo_rendering")]
    private static extern nint nv_d3d_import(nint target, nint source);

    private static void WriteWindowsOutputCounts()
    {
        if (!OperatingSystem.IsWindows() ||
            Environment.GetEnvironmentVariable("NANOVIDEO_PLAYBACK_EVIDENCE") is not { Length: > 0 } directory)
        {
            return;
        }
        try
        {
            nv_d3d11_output_counts(out var passes, out var shared, out var terminal, out var direct);
            nv_d3d_import_counts(out var opened, out var reused, out var live);
            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, "windows.csv"),
            [
                "recordedPasses,sharedOutputs,terminalPixelOutputs,directOutputs,virtualOnly,imports,reusedImports,liveImports",
                $"{passes},{shared},{terminal},{direct},{nv_d3d_virtual_displays()},{opened},{reused},{live}"
            ]);
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            // The same managed probe also measures previous native builds.
        }
    }

    private static int VerifyWindowsTextures()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The D3D11 texture probe requires Windows.");
        }
        const string PATTERN = """
            float energy;
            float4 PSMain(float4 p : SV_Position) : SV_Target
            {
                uint2 pixel = (uint2)p.xy;
                return float4(pixel.x & 255, pixel.y & 255, energy, 255) / 255.0;
            }
            """;
        using var session = GpuRenderSession.TryCreate(512L << 20, out var reason) ??
            throw new InvalidOperationException(reason);
        using var scope = session.Activate();
        VerifyWindowsImports(session.Device);
        using var pass = new RuntimeEffectPass(PATTERN, backend: ShaderBackend.Gpu);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var pending = new Queue<(int Index, GpuTexture Texture)>();
        var stats = new ShaderTransfers();
        const int COUNT = 36;
        try
        {
            for (var index = 0; index < COUNT; index++)
            {
                var size = index is >= 12 and < 24 ? new SKSizeI(3840, 2160) : new SKSizeI(257, 129);
                var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                var frame = session.Submit(info, canvas =>
                    pass.Draw(canvas, size, new(index, new(FPS)), index, transfers: stats));
                pending.Enqueue((index, frame));
                if (pending.Count == 3)
                {
                    Check();
                }
            }
            while (pending.Count > 0)
            {
                Check();
            }
        }
        finally
        {
            while (pending.TryDequeue(out var entry))
            {
                entry.Texture.Dispose();
            }
        }
        nv_d3d11_output_counts(out var passes, out var shared, out var terminal, out var direct);
        var disabled = Environment.GetEnvironmentVariable("NANOVIDEO_D3D11_DIRECT_OUTPUT") == "0";
        if (shared != COUNT || terminal != COUNT || direct != (disabled ? 0UL : COUNT) ||
            stats.ReadbackBytes != 0 || stats.TextureFallbackReason is not null)
        {
            throw new InvalidOperationException($"Unexpected D3D11 path: {passes}/{shared}/{terminal}/{direct}, {stats.TextureFallbackReason}");
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            phase = "windows-textures", passes, shared, terminal, direct,
            pixelDigest = Convert.ToHexString(digest.GetHashAndReset())
        }));
        return 0;

        void Check()
        {
            var (index, texture) = pending.Dequeue();
            using var owned = texture;
            using var image = texture.Readback();
            using var bitmap = SKBitmap.FromImage(image);
            digest.AppendData(bitmap.GetPixelSpan());
            foreach (var (x, y) in new[] { (0, 0), (35, 71), (image.Width - 1, image.Height - 1) })
            {
                if (bitmap.GetPixel(x, y) != new SKColor((byte)x, (byte)y, (byte)index))
                {
                    throw new InvalidOperationException($"Wrong channels, orientation or frame at {index} ({x},{y}).");
                }
            }
        }
    }

    private static void VerifyWindowsImports(nint producer)
    {
        var vendor = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_GPU_BACKEND") switch
        {
            "qsv" or "intel_mf" => 0x8086u,
            "nvenc" => 0x10deu,
            "amf" => 0x1002u,
            _ => 0u
        };
        var cached = Environment.GetEnvironmentVariable("NANOVIDEO_D3D11_IMPORT_CACHE") != "0";
        nv_d3d_import_counts(out var initial, out var hits, out var alive);
        var references = new Stack<nint>();
        nint Track(nint value)
        {
            if (value == 0)
            {
                throw new InvalidOperationException("D3D11 resource creation failed.");
            }
            references.Push(value);
            return value;
        }
        try
        {
            var left = Track(nv_d3d_device(vendor, out _, out _, out _));
            var right = Track(nv_d3d_device(vendor, out _, out _, out _));
            var texture = Track(nv_d3d_texture(producer, 127, 37, 28));
            var first = Track(nv_d3d_import(left, texture));
            var repeat = Track(nv_d3d_import(left, texture));
            var other = Track(nv_d3d_import(right, texture));
            var rebound = Track(nv_d3d_import(left, texture));
            nv_d3d_import_counts(out var opened, out var reused, out var live);
            if (first == other || rebound == other || (cached && first != repeat) ||
                opened - initial != (cached ? 3UL : 4UL) || reused - hits != (cached ? 1UL : 0UL) ||
                live - alive != (cached ? 1UL : 0UL))
            {
                throw new InvalidOperationException("D3D11 import ownership did not follow the active window device.");
            }
        }
        finally
        {
            while (references.TryPop(out var value))
            {
                Marshal.Release(value);
            }
        }
        nv_d3d_import_counts(out _, out _, out var remaining);
        if (remaining != alive)
        {
            throw new InvalidOperationException("A window alias outlived the producer texture.");
        }
    }
}
