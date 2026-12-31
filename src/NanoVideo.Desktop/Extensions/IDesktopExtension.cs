namespace NanoVideo.Desktop.Extensions;

/// <summary>A separately installed and authorized full-trust desktop extension. Release external subscriptions on disposal.</summary>
public interface IDesktopExtension : IDisposable
{
    void Register(DesktopExtensionRegistry registry);
}
