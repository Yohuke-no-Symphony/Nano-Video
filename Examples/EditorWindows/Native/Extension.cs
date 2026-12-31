using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Extensions;

namespace Guides;

public sealed class Extension : IDesktopExtension
{
    public void Register(DesktopExtensionRegistry registry)
    {
        registry.RegisterWindow("guides", "Guides/Timeline", context =>
            new GuideView { DataContext = new GuideViewModel(context) });
        registry.RegisterCommand("Guides/Compare", context => context.Open("guides", null, true));
        registry.RegisterDrawer(typeof(ClipTransform).FullName!, nameof(ClipTransform.Opacity), context =>
            new OpacityView { DataContext = new OpacityViewModel(context) });
    }

    public void Dispose()
    {
    }
}
