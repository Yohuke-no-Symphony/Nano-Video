namespace NanoVideo.Desktop.Extensions;

public sealed record DesktopExtensionManifest(string Id, string Version, int ApiVersion, string AvaloniaVersion,
    string Assembly, string EntryType, string[]? Dependencies = null);
