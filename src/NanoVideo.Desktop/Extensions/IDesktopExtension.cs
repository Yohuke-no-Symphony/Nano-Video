namespace NanoVideo.Desktop.Extensions;

/// <summary>A project editor tool loaded in the desktop process after project authorization. Release external subscriptions on disposal.</summary>
public interface IDesktopExtension : IDisposable
{
    void Register(DesktopExtensionRegistry registry);
}
