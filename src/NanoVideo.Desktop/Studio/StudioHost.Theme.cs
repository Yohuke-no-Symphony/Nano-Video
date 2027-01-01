using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioHost
{
    private readonly List<ThemeDraft> themePreviews = [];

    internal void Preview(ThemeDraft draft)
    {
        themePreviews.Remove(draft);
        themePreviews.Add(draft);
        ApplyTheme();
    }

    internal void EndPreview(ThemeDraft draft)
    {
        if (themePreviews.Remove(draft))
        {
            ApplyTheme();
        }
    }

    private void ApplyTheme()
    {
        if (Avalonia.Application.Current is App app && app.Dispatcher.CheckAccess())
        {
            var draft = themePreviews.LastOrDefault();
            app.Theme.Apply(draft?.Snapshot(Settings.Theme) ?? Settings.Theme);
        }
    }
}
