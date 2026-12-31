using NanoVideo.Core.Assets;

namespace NanoVideo.Desktop.Extensions;

/// <summary>Read-only inputs captured for a single preview. Await the catalog without blocking the UI thread.</summary>
public sealed record DesktopPreviewContext(AssetInfo Asset, Task<AssetReader> AssetDatabase);
