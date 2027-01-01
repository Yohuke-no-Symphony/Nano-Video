using System.Reflection;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Scripting;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Desktop.Extensions;

public sealed class DesktopEditorContext
{
    internal DesktopEditorContext(Guid instanceId, Guid? assetId, Func<EditorSnapshot> snapshot,
        Func<EditorSelection> selection, Func<EditorChangeSet, bool, Task> apply,
        Action<string, Guid?, bool> open, Action close, Func<bool, Task> history)
    {
        InstanceId = instanceId;
        AssetId = assetId;
        Snapshot = snapshot;
        Selection = selection;
        ApplyAsync = apply;
        Open = open;
        Close = close;
        HistoryAsync = history;
    }

    public Guid InstanceId { get; }
    public Guid? AssetId { get; }
    /// <summary>Optional local view preferences. The host keeps them separate from project data and drafts.</summary>
    public string? LocalState { get; set; }
    public Func<EditorSnapshot> Snapshot { get; }
    public Func<EditorSelection> Selection { get; }
    public Func<EditorChangeSet, bool, Task> ApplyAsync { get; }
    public Action<string, Guid?, bool> Open { get; }
    public Action Close { get; }
    public Func<bool, Task> HistoryAsync { get; }
    internal Func<SettingsValues> Preferences { get; init; } = () => new();

    /// <summary>Returns a local settings copy while this context belongs to the current project.</summary>
    public T GetPreferences<T>() where T : class, new()
    {
        var type = typeof(T);
        var page = type.GetCustomAttribute<PreferencesAttribute>() ?? throw new ArgumentException(type.FullName);
        return Preferences().Pages.TryGetValue(page.Id ?? type.FullName!, out var data)
            ? DataAssetJson.Deserialize<T>(data) : new T();
    }

    public event Action? Changed;
    internal void Notify() => Changed?.Invoke();
    internal void Disconnect() => Changed = null;
}
