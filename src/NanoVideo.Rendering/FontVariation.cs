using System.Runtime.InteropServices;
using HarfBuzzSharp;
using SkiaSharp;

namespace NanoVideo.Rendering;

// SkiaSharp has no weight-axis API and some backends only expose the first collection face.
// Both shaping and rasterization use the resulting standalone font with all glyphs and layout tables.
internal static partial class FontVariation
{
    private const string LIBRARY = "libHarfBuzzSharp";
    private const uint WEIGHT = 0x77676874; // wght

    internal static SKTypeface? Open(string path, int index, int weight)
    {
        using var source = SKData.Create(path);
        if (source is null || source.IsEmpty || index < 0)
        {
            return null;
        }

        using var blob = new Blob(source.Data, checked((int)source.Size), MemoryMode.ReadOnly);
        if (index >= blob.FaceCount)
        {
            return null;
        }
        using var face = new Face(blob, index);
        if (face.GlyphCount == 0)
        {
            return null;
        }
        var input = CreateInput();
        if (input == 0)
        {
            throw new OutOfMemoryException();
        }
        nint pinned = 0;
        nint result = 0;
        try
        {
            KeepEverything(input);
            var variable = weight > 0 && PinWeight(input, face.Handle, WEIGHT, weight) != 0;
            if (!variable && !source.AsSpan().StartsWith("ttcf"u8))
            {
                return SKTypeface.FromData(source);
            }

            pinned = Subset(face.Handle, input);
            if (pinned == 0)
            {
                return null;
            }
            result = ReferenceBlob(pinned);
            var data = GetData(result, out var length);
            using var bytes = SKData.CreateCopy(data, length);
            return SKTypeface.FromData(bytes);
        }
        finally
        {
            if (result != 0)
            {
                DestroyBlob(result);
            }
            if (pinned != 0)
            {
                DestroyFace(pinned);
            }
            DestroyInput(input);
        }
    }

    [LibraryImport(LIBRARY, EntryPoint = "hb_subset_input_create_or_fail")]
    private static partial nint CreateInput();

    [LibraryImport(LIBRARY, EntryPoint = "hb_subset_input_destroy")]
    private static partial void DestroyInput(nint input);

    [LibraryImport(LIBRARY, EntryPoint = "hb_subset_input_keep_everything")]
    private static partial void KeepEverything(nint input);

    [LibraryImport(LIBRARY, EntryPoint = "hb_subset_input_pin_axis_location")]
    private static partial int PinWeight(nint input, nint face, uint axis, float value);

    [LibraryImport(LIBRARY, EntryPoint = "hb_subset_or_fail")]
    private static partial nint Subset(nint face, nint input);

    [LibraryImport(LIBRARY, EntryPoint = "hb_face_destroy")]
    private static partial void DestroyFace(nint face);

    [LibraryImport(LIBRARY, EntryPoint = "hb_face_reference_blob")]
    private static partial nint ReferenceBlob(nint face);

    [LibraryImport(LIBRARY, EntryPoint = "hb_blob_get_data")]
    private static partial nint GetData(nint blob, out uint length);

    [LibraryImport(LIBRARY, EntryPoint = "hb_blob_destroy")]
    private static partial void DestroyBlob(nint blob);
}
