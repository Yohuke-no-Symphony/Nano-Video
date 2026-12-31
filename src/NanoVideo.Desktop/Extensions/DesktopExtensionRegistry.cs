using Avalonia.Controls;
using Avalonia.Styling;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Extensions;

public sealed class DesktopExtensionRegistry
{
    internal DesktopExtensionRegistry(string id) => Id = id;

    public string Id { get; }
    internal Dictionary<string, (string Menu, Func<DesktopEditorContext, Control> Create)> Windows { get; } = [];
    internal Dictionary<string, Action<DesktopEditorContext>> Commands { get; } = [];
    internal Dictionary<(string Target, string? Field), Func<DesktopInspectorContext, Control>> Inspectors { get; } = [];
    internal Dictionary<string, Func<DesktopPreviewContext, Control>> Previews { get; } = [];
    internal List<Func<IStyle>> Styles { get; } = [];

    public void RegisterWindow(string id, string menuPath, Func<DesktopEditorContext, Control> create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(menuPath);
        ArgumentNullException.ThrowIfNull(create);
        Windows.Add(id, (menuPath, create));
    }

    public void RegisterCommand(string menuPath, Action<DesktopEditorContext> command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(menuPath);
        ArgumentNullException.ThrowIfNull(command);
        Commands.Add(menuPath, command);
    }

    public void RegisterInspector(string target, Func<DesktopInspectorContext, Control> create) =>
        Inspectors.Add((target, null), create);

    /// <summary>Creates an independent preview per Inspector. The control owns playback until it is hidden or detached.</summary>
    public void RegisterPreview(string target, Func<DesktopPreviewContext, Control> create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentNullException.ThrowIfNull(create);
        Previews.Add(target, create);
    }

    public void RegisterDrawer(string target, string field, Func<DesktopInspectorContext, Control> create) =>
        Inspectors.Add((target, field), create);

    /// <summary>Returns a distinct set of local styles and resources for each extension root.</summary>
    public void RegisterStyles(Func<IStyle> create) => Styles.Add(create);

    internal Control Decorate(Control control)
    {
        foreach (var create in Styles)
        {
            control.Styles.Add(create());
        }
        return control;
    }

    internal bool Handles(InspectorBinding binding) => Inspectors.ContainsKey((binding.Target, null)) ||
        binding.Fields.Any(field => Inspectors.ContainsKey((binding.Target, field.Id)));
}
