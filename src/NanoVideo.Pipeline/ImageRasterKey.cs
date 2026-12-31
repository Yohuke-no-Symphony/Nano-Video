using NanoVideo.Core.Projects;
using NanoVideo.Rendering;

namespace NanoVideo.Pipeline;

// The imported object owns a fixed set of immutable mip levels and import settings.
internal readonly record struct ImageRasterKey(ImportedImage Source, LayerLayout Placement, bool Crop,
    int Divisor, bool AllowLossy, ClipTransform? Transform = null);
