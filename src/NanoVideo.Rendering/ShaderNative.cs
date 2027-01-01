using System.Runtime.InteropServices;

namespace NanoVideo.Rendering;

internal static partial class ShaderNative
{
    private const string LIBRARY = "nanovideo_rendering";
    private const string INPUT_STAGING = "nv_hlsl_input_staging";
    private const string TRANSFERS = "nv_hlsl_image_transfers";
    private const string VERSIONED_IMAGE = "nv_hlsl_set_image_versioned";
    private const string HISTORY_CHECKPOINT = "nv_hlsl_history_checkpoint";
    private const string SHARE_DEVICE = "nv_hlsl_share_device";
    private static readonly Lazy<nint> rendering = new(() => Open(LIBRARY));
    private static readonly Lazy<bool> hasStaging = new(() => NativeLibrary.TryGetExport(rendering.Value, INPUT_STAGING, out _));
    private static readonly Lazy<bool> hasTransfers = new(() => NativeLibrary.TryGetExport(rendering.Value, TRANSFERS, out _));
    private static readonly Lazy<bool> hasImageVersions = new(() => NativeLibrary.TryGetExport(rendering.Value, VERSIONED_IMAGE, out _));
    private static readonly Lazy<bool> hasHistoryCheckpoint = new(() => NativeLibrary.TryGetExport(rendering.Value, HISTORY_CHECKPOINT, out _));
    private static readonly Lazy<bool> hasTextureSharing = new(() => NativeLibrary.TryGetExport(rendering.Value, SHARE_DEVICE, out _));
    private static readonly Lazy<nint> compiler = new(() => Load("dxcompiler", "DxcCreateInstance"));
    private static readonly Lazy<nint> cpu = new(() => Load("vk_swiftshader", "vkGetInstanceProcAddr"));
    private static readonly Lazy<nint> gpu = new(() => Load(OperatingSystem.IsMacOS() ? "MoltenVK" : "vulkan-1",
        "vkGetInstanceProcAddr", OperatingSystem.IsWindows()));

    static ShaderNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(ShaderNative).Assembly, (name, _, _) =>
            name == LIBRARY ? rendering.Value : 0);
    }

    internal static nint Compiler => compiler.Value;
    internal static bool HasInputStaging => hasStaging.Value;
    internal static bool HasTransfers => hasTransfers.Value;
    internal static bool HasImageVersions => hasImageVersions.Value;
    internal static bool HasHistoryCheckpoint => hasHistoryCheckpoint.Value;
    internal static bool HasTextureSharing => hasTextureSharing.Value;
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

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_configure")]
    internal static partial int Configure(ShaderHandle handle, int columns, int rows, int elements, int blend);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_instances")]
    internal static partial void SetInstances(ShaderHandle handle, int count);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_bind_resource", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void BindResource(ShaderHandle handle, string name, int source);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_history_create")]
    internal static partial ShaderStorage CreateHistory();

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_history_clone")]
    internal static partial ShaderStorage CloneHistory(ShaderStorage history);

    [LibraryImport(LIBRARY, EntryPoint = HISTORY_CHECKPOINT)]
    internal static partial ShaderStorage CheckpointHistory(ShaderStorage history);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_history_destroy")]
    internal static partial void DestroyHistory(nint history);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_history_bytes")]
    internal static partial long HistoryBytes(ShaderStorage history);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_history_error")]
    private static partial nint HistoryErrorText(ShaderStorage history);

    internal static string Error(ShaderStorage history) => Marshal.PtrToStringUTF8(HistoryErrorText(history)) ?? "HLSL";

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_begin_frame")]
    internal static partial nint BeginFrame(ShaderStorage history, int mode);

    [LibraryImport(LIBRARY, EntryPoint = SHARE_DEVICE)]
    internal static partial int ShareDevice(nint batch, nint driver, nint device);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_share_texture", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ShareTexture(nint batch, int index, string name, nint texture, int width, int height, int format);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_record")]
    internal static partial int Record(ShaderHandle handle, nint batch, nint driver, int width, int height, int index, int readback);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_submit_image")]
    internal static partial int Submit(nint batch, out ShaderImage output);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_end_frame")]
    internal static partial void EndFrame(nint batch);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_buffer", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SetBuffer(ShaderHandle handle, string name, ReadOnlySpan<float> values, int count);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_image", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetImage(ShaderHandle handle, string name, nint pixels, int width, int height, int floating);

    [LibraryImport(LIBRARY, EntryPoint = VERSIONED_IMAGE, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetImageVersioned(ShaderHandle handle, string name, nint pixels, int width, int height,
        int floating, ulong version);

    [LibraryImport(LIBRARY, EntryPoint = TRANSFERS)]
    internal static partial void Transfers(ShaderImage image, out ShaderTransferSample transfers);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_batch_transfers")]
    internal static partial void BatchTransfers(nint batch, out ShaderTransferSample transfers);

    [LibraryImport(LIBRARY, EntryPoint = INPUT_STAGING, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint InputStaging(ShaderHandle handle, nint driver, string name, int width, int height,
        int floating, nuint bytes);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_set_sampler", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetSampler(ShaderHandle handle, string name, int sampler);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_draw_image")]
    internal static partial int Draw(ShaderHandle handle, nint driver, int width, int height, out ShaderImage output);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_image_pixels")]
    internal static partial nint ImagePixels(ShaderImage image, nuint size);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_image_release")]
    internal static partial void ReleaseImage(nint image);

    [LibraryImport(LIBRARY, EntryPoint = "nv_hlsl_reset")]
    internal static partial void Reset(ShaderHandle handle);
}
