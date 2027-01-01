using System.Reflection;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>Reads a new typed copy from the current snapshot. Mutating a copy has no effect on the project.</summary>
public static class SettingsAccess
{
    public static T GetSettings<T>(this FrameContext frame) where T : class, new() =>
        frame.AssetDatabase.Settings.GetSettings<T>();

    public static T GetSettings<T>(this EditorSnapshot editor) where T : class, new() =>
        editor.Settings.GetSettings<T>();

    public static T GetSettings<T>(this SettingsValues settings) where T : class, new()
    {
        var type = typeof(T);
        var page = type.GetCustomAttribute<ProjectSettingsAttribute>()
            ?? throw new ArgumentException(type.FullName);
        return settings.Pages.TryGetValue(page.Id ?? type.FullName!, out var data)
            ? DataAssetJson.Deserialize<T>(data) : new T();
    }
}
