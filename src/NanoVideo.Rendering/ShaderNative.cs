using System.Runtime.InteropServices;

namespace NanoVideo.Rendering;

internal static partial class ShaderNative
{
    private const string LIBRARY = "nanovideo_rendering";
    private static readonly Lazy<nint> compiler = new(() => Load("dxcompiler", "DxcCreateInstance"));
    private static readonly Lazy<nint> cpu = new(() => Load("vk_swiftshader", "vkGetInstanceProcAddr"));
    private static readonly Lazy<nint> gpu = new(() => Load(OperatingSystem.IsMacOS() ? "MoltenVK" : "vulkan-1",
        "vkGetInstanceProcAddr", OperatingSystem.IsWindows()));

    static ShaderNative()
    {
        var rendering = new Lazy<nint>(() => Open(LIBRARY));
        NativeLibrary.SetDllImportResolver(typeof(ShaderNative).Assembly, (name, _, _) =>
            name == LIBRARY ? rendering.Value : 0);
    }

    internal static nint Compiler => compiler.Value;
    internal static nint Driver(ShaderBackend backend) => backend == ShaderBackend.Cpu ? cpu.Value : gpu.Value;

    private static nint Load(string name, string entry, bool system = false)
    {
        var library = Open(name, system);
        try
        {
            return NativeLibrary.GetExport(library, entry);
        }
        catch
        {
            NativeLibrary.Free(library);
            throw;
        }
    }

    private static nint Open(string name, bool system = false)
    {
        var path = Path.Combine(system ? Environment.SystemDirectory : AppContext.BaseDirectory,
            OperatingSystem.IsMacOS() ? $"lib{name}.dylib" : $"{name}.dll");
        return NativeLibrary.Load(path, typeof(ShaderNative).Assembly,
            DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32);
    }

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_create")]
    internal static partial ShaderHandle Create();

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_destroy")]
    internal static partial void Destroy(nint handle);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_error")]
    private static partial nint ErrorText(ShaderHandle handle);

    internal static string Error(ShaderHandle handle) => Marshal.PtrToStringUTF8(ErrorText(handle)) ?? "HLSL";

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_fields")]
    private static partial nint FieldText(ShaderHandle handle);

    internal static string Fields(ShaderHandle handle) => Marshal.PtrToStringUTF8(FieldText(handle)) ?? "";

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_compile", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Compile(ShaderHandle handle, nint create, string source, string entry, string profile);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_spirv", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AddSpirv(ShaderHandle handle, byte[] code, nuint size, string entry);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_value", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetValue(ShaderHandle handle, string name, ReadOnlySpan<float> values, int count);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_enable_high_precision")]
    internal static partial void EnableHighPrecision(ShaderHandle handle);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_buffer", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SetBuffer(ShaderHandle handle, string name, ReadOnlySpan<float> values, int count);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_image", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetImage(ShaderHandle handle, string name, nint pixels, int width, int height, int floating);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_sampler", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetSampler(ShaderHandle handle, string name, int sampler);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_draw")]
    internal static partial int Draw(ShaderHandle handle, nint driver, int width, int height, nint output);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_reset")]
    internal static partial void Reset(ShaderHandle handle);
}
