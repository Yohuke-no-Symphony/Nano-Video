# Editor windows and desktop extensions

English · [简体中文](editor-windows.zh-CN.md)

Use **View → Editor windows** to open tools. Selecting an existing window focuses it. New instance creates an independent window. Drag a tab to dock or float it, or use the context menu. Built-in editors work without granting a project permission to run C#.

## Build a persistent project window

The [project example](../Examples/EditorWindows/Project/Assets/Editor/Guides.cs) includes a window, a local style sheet and an [Inspector drawer](../Examples/EditorWindows/Project/Assets/Editor/Fade.cs). Place these three window files together under `Assets/Editor/`. Refresh assets, review the C# and grant project trust to run **Tools → Guides**. Open a second instance to compare two positions. The vector fields and drawing surface share a worker-owned value. Only use scripts you trust. Worker code runs with your operating system permissions.

**Guides.cs**

```csharp
using System;
using System.Globalization;
using NanoVideo.Scripting;

[EditorWindowMenu("Tools/Guides", Id = "sample.guides", View = "Guides.axaml")]
public sealed class Guides : EditorWindow
{
    private double x = 500;
    private double y = 80;
    private (double X, double Y)? drag;

    public override string SaveLocalState() => FormattableString.Invariant($"{x:R},{y:R}");

    public override void RestoreLocalState(string state)
    {
        var parts = state.Split(',');
        if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var a) &&
            double.TryParse(parts[1], CultureInfo.InvariantCulture, out var b))
        {
            (x, y) = (a, b);
        }
    }

    public override void CreateGUI(EditorWindowContext ui)
    {
        if (ui.Button("reset", "Center"))
        {
            (x, y) = (500, 80);
        }
        var pad = ui.Canvas("guides", height: 160);
        if (pad.Event.Kind is "down" or "drag")
        {
            drag = (pad.Event.X, pad.Event.Y);
        }
        if (pad.Event.Kind == "up")
        {
            (x, y) = (pad.Event.X, pad.Event.Y);
            drag = null;
        }
        if (ui.Event.Kind == "cancel")
        {
            drag = null;
        }
        var current = drag ?? (x, y);
        var point = ui.Vector("offset", current.Item1, current.Item2);
        if (ui.Event is { Target: "offset", Kind: "change" })
        {
            (x, y) = point;
        }
        pad.Rect(0, 0, pad.Width, pad.Height, 0xff20252e);
        pad.Line(point.X, 0, point.X, pad.Height, 0xff73d8c1);
        pad.Line(0, point.Y, pad.Width, point.Y, 0xff73d8c1);
        pad.Text(ui.Snapshot.TimelineName, 8, 8, 13, 0xffe1e5e7);
    }
}
```

**Guides.axaml**

```xml
<StackPanel xmlns="https://github.com/avaloniaui"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
            xmlns:nv="using:NanoVideo" Margin="10" Spacing="8">
    <StackPanel.Styles>
        <StyleInclude Source="Guides.Styles.axaml"/>
    </StackPanel.Styles>
    <Grid ColumnDefinitions="*,Auto" ColumnSpacing="8">
        <nv:VectorEditor x:Name="offset" Step="0.1"/>
        <Button Grid.Column="1" Classes="local" Command="{Binding reset}"/>
    </Grid>
    <nv:Canvas x:Name="guides"/>
</StackPanel>
```

**Guides.Styles.axaml**

```xml
<Styles xmlns="https://github.com/avaloniaui">
    <Style Selector="Button.local">
        <Setter Property="Padding" Value="10,4"/>
        <Setter Property="Foreground" Value="{DynamicResource WorkbenchText}"/>
    </Style>
    <Style Selector="Button.local:pointerover">
        <Setter Property="Opacity" Value="0.9"/>
    </Style>
</Styles>
```

Each [EditorWindow](../src/NanoVideo.Scripting/EditorWindow.cs) receives an [EditorWindowContext](../src/NanoVideo.Scripting/EditorWindowContext.cs) on each update. Store field values on the instance. The current event supplies the changed value. Stable keys connect controls to AXAML. Declare every named interactive control on each redraw. Pure C# layouts can omit `View`. The host appends controls that have no AXAML slot.

| Purpose | API |
| --- | --- |
| Register | Give each public, concrete class a public parameterless constructor, unique menu path and stable ID. Omitting `Id` uses the fully qualified type name. |
| Open or focus | From an input event call `ui.GetWindow<T>(assetId)`, `ui.CreateWindow<T>(assetId)` or `ui.Open(id, assetId, newInstance)`. Read `AssetId` and `InstanceId` on the context. Use `ui.Close()` or `ui.Repaint()` to close or redraw. |
| Read | Inspect `Snapshot`, `Selection`, `Snapshot.AssetDatabase` and the playhead in `Selection.Time`. Override `OnSelectionChange` and `OnProjectChange` for selection and revision changes. Use `Snapshot.Editor.PingObject(id)` to locate an asset. |
| Lay out controls | `ToolBar`, `Row`, `Column`, `Label`, `Button`, `Number`, `Scalar`, `Text`, `Toggle`, `Vector`, `List`, `ReorderList`, `Tree` and `Canvas`. Tree paths use slashes. The vector control sends `preview`, `change` and `cancel`. |
| Draw and interact | `Rect`, `Outline`, `Ellipse`, `Line`, `Text` and `Image` use X coordinates from 0 to 1000. Y, stroke and type sizes use logical pixels. Colors accept ARGB values or workbench brush names. Image IDs identify project images. Handle `down`, `drag`, `up`, `move`, `wheel`, `key`, `focus`, `blur`, `drop` and `cancel`. The host captures pointer drags. Escape and capture loss cancel an active drag. Use `Delta` for custom zoom and `AssetId` on drops from the asset tree. |
| Change the project | Propose one `EditorChangeSet` with the current revision and timeline. Use `ui.Preview(changes)` while dragging, then `ui.Apply(changes)` on release. Discard temporary values on cancel. A single text or timing edit enters undo history once. Other timeline edits and asset batches use review dialogs. |

The desktop checks the active instance, trust generation, selection, source, revision, timeline, locks and project constraints. Edits are available while stopped. Keep draft state separate from applied edits. Docking and switching layouts retain the running session. Window identity and layout are local. `SaveState()` and `RestoreState(string)` opt into an in-memory checkpoint across script replacement and worker restart. The replacement must compile, restore and render its first view before taking over. A broken replacement leaves the previous worker interactive and shows the diagnostic. When the active worker itself fails, use Retry to restart it from the last successful checkpoint. Closing a project or revoking trust ends its sessions.

When switching or closing a project, the desktop writes the open instance IDs, dock groups and floating window bounds to a local workspace keyed by the absolute project path. A moved or copied project starts with a fresh workspace. Missing extensions are skipped without discarding their saved slots. Trust is checked again before any script starts.

Use `SaveLocalState()` and `RestoreLocalState(string)` for view preferences such as zoom or selection. Native windows can use `DesktopEditorContext.LocalState`. Returning `null` opts out. A new instance starts with its own defaults. The normal menu command reuses the last closed instance’s preferences for the same window type and resource. Preferences are stored as plain text. Keep secrets, uncommitted changes and project data out of them. Temporary `SaveState()` checkpoints end with the worker session.

The desktop compiles project tools with their runtime dependencies. Preview and export compile runtime files independently and exclude `Assets/Editor/`. Put rendering helpers outside that directory. A broken editor can be repaired without blocking unrelated windows or export. The project and asset packages retain source and templates. Render snapshots exclude editor code and uncommitted drafts.

## Reuse workbench controls in project windows

The numeric fields and row grips from the [bone and motion editors](rig-editing.md) are available in project AXAML. The script only needs `NanoVideo.Scripting`. Declare the same keys on every redraw.

| AXAML and script | Interaction |
| --- | --- |
| `<nv:ScalarEditor Value="{Binding speed}" Step="0.05" Minimum="0" Maximum="2"/>` with `ui.Scalar("speed", speed)` | Set `Integer="True"` to round. A drag sends `preview`, release or a confirmed text edit sends `change`, and Escape during a drag sends `cancel`. Store the returned value on `change`. Existing `ui.Number` calls also bind to this control. |
| `<nv:VectorEditor x:Name="offset" Compact="True"/>` with `ui.Vector("offset", x, y)` | The compact display shortens unfocused numbers. Editing and dragging retain the original precision. |
| `<nv:ToolBar x:Name="tools"><Button Command="{Binding apply}" Icon="Save"/></nv:ToolBar>` | Declare `ui.Button("apply", "Save")` inside `ui.ToolBar("tools", () => { ... })`. The bar wraps at narrow widths. Icon buttons use the script label for their tooltip and accessible name. |
| `<nv:ReorderList ItemsSource="{Binding layers}"/>` with `ui.ReorderList("layers", names, selected)` | This returns the selected index. A grip drag or Alt+Up/Down sends `reorder`. Check `ui.Event.Target == "layers"`, remove the item at `FromIndex` and insert it at the final `ToIndex` before rendering the updated list. Existing `ui.List` calls also bind to this control. |
| `<TreeView ItemsSource="{Binding hierarchy}"/>` with `ui.Tree("hierarchy", paths, selected)` | Use slash-separated paths. Branches keep their collapsed state when the same paths appear after an update. |

`canvas.Rect(0, 0, 1000, 24, "WorkbenchAccent")` uses the current accent brush. Line, rectangle, outline, ellipse and text commands accept `WorkbenchAccent`, `WorkbenchBackground`, `WorkbenchSurface`, `WorkbenchBorder`, `WorkbenchText`, `WorkbenchMuted`, `WorkbenchSelection`, `WorkbenchMenuPressed`, `WorkbenchOnAccent`, `WorkbenchButton`, `WorkbenchButtonBorder`, `WorkbenchTool`, `WorkbenchHover`, `WorkbenchField` and `WorkbenchFieldBorder`. The surface refreshes the brushes when the theme changes. Use `PropertyField` for project properties in a custom Inspector.

### Combine controls in a row

Bind `<ListBox ItemsSource="{Binding layers}"/>` to `ui.ListRows`, or `<nv:ReorderList ItemsSource="{Binding layers}"/>` to `ui.ReorderRows`. Both methods return the selected index and accept `dropExtensions`. Existing string lists keep using `ui.List` and `ui.ReorderList`.

Give every `EditorListRow` a stable, nonempty key unique within its list. The host combines the title with optional detail text, a workbench icon, a checkbox and a button in a compiled template. Omit `Checked` or `Action` to hide the corresponding control. Text is literal. Project scripts cannot provide a XAML row template.

```csharp
if (ui.Event is { Kind: "rowToggle", Target: "layers", RowKey: "body" })
{
    visible = ui.Event.Number == 1;
}
if (ui.Event is { Kind: "rowAction", Target: "layers", RowKey: "body" })
{
    ui.Snapshot.Editor.PingObject(imageId);
}
selected = ui.ReorderRows("layers",
    [new EditorListRow("body", "Body", "Base layer", "Image", visible, "Locate")],
    selected, dropExtensions: [".png"]);
```

Here `visible`, `selected` and the image GUID `imageId` belong to the window. A toggle requests `Number` of 1 or 0. Return the accepted value in the next row. `RowKey` and zero-based `RowIndex` identify the affected item for selection, checkbox and button events, the source for `reorder` and the target for `drop`. Empty space has no key and index −1.

### Drop project references onto a list

Pass `dropExtensions` to `ui.List` or `ui.ReorderList` to accept assets from the Project panel. An omitted or empty list disables drops. Extensions are case-insensitive and the leading dot is optional. The desktop highlights a valid target. The worker receives `Kind = "drop"`, the list key in `Target`, the project GUID in `AssetId` and the zero-based row in `ToIndex`. Empty space gives `-1`. The script decides how to update the list. A drop keeps the current selection and is separate from a grip `reorder` event.

For example, bind `<ListBox ItemsSource="{Binding motions}" Height="120"/>`. Store a `List<Guid> motions` and an `int selected` on the window. In `CreateGUI`, replace a row or append on empty space. This changes only the window's own references.

```csharp
var assets = ui.Snapshot.AssetDatabase;
if (ui.Event is { Kind: "drop", Target: "motions", AssetId: { } id, ToIndex: var row } &&
    assets.GetAssetInfo(id) is { Missing: false, Extension: ".nvanim" })
{
    if (row == -1)
    {
        motions.Add(id);
    }
    else if ((uint)row < motions.Count)
    {
        motions[row] = id;
    }
}
var names = motions.Select(key => assets.GetAssetInfo(key)?.Name ?? key.ToString());
selected = ui.List("motions", names, selected, dropExtensions: [".nvanim"]);
```

## Bind a custom Inspector

Place the following files in `Assets/Editor/` as `Fade.cs` and `Opacity.axaml`. Select a clip to test the transform field in the main or pinned Inspector. The same `View` property works on `[CustomEditor]`. The field key refers to a stable input ID. Unplaced fields keep their standard controls. Card menus, enablement, validation, ranges, keyframes and history remain host responsibilities. Use the card menu to switch to the standard form. See the [Inspector API](inspector-api.md) for component declarations.

```csharp
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

[PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity), View = "Opacity.axaml")]
public sealed class Fade : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Default();
        if (ui.Button("fade", "Fade"))
        {
            ui.Set(ui.Property!, .4);
        }
    }
}
```

```xml
<StackPanel xmlns="https://github.com/avaloniaui" xmlns:nv="using:NanoVideo" Spacing="4">
    <nv:PropertyField Key="Opacity"/>
    <Button Command="{Binding fade}"/>
</StackPanel>
```

## Supported project markup

Project AXAML uses a checked subset of Avalonia markup. The host constructs the controls. `x:Class`, CLR types, arbitrary bindings, method handlers, external URIs and executable markup are rejected. Use relative file references within `Assets/`. Files receive metadata and participate in dependency tracking, move and copy operations and package export.

- Use `UserControl`, `StackPanel`, `Grid`, `DockPanel`, `ScrollViewer`, `Border`, `TextBlock`, `Button`, `TextBox`, `NumericUpDown`, `CheckBox`, `ListBox` and `TreeView`. The `using:NanoVideo` namespace adds `ToolBar`, `Canvas`, `InspectorSection`, `InspectorRow`, `ScalarEditor`, `VectorEditor`, `ReorderList`, `WorkbenchIcon`, `PropertyField` and `Include`.
- Match an input key with `x:Name` or a simple `{Binding key}` for `Text`, `Value`, `IsChecked`, `ItemsSource` or `Command`. Layout properties include grid tracks, row and column placement, alignment, size, spacing and padding.
- Attach `StyleInclude` to local styles. Use a control type followed by class, name or state selectors. Use `ResourceInclude` for local solid brushes and `DynamicResource` for workbench colors such as `WorkbenchAccent`. Use `<nv:Include Source="Part.axaml"/>` for reusable view fragments. The host reports missing references, cycles and invalid field names. `.nvstyle` remains the text style format for the rendered picture.

## Install a full Avalonia extension

Build the [native sample](../Examples/EditorWindows/Native/Guides.csproj) from the repository root.

```sh
dotnet build Examples/EditorWindows/Native/Guides.csproj -c Release
```

Install `Examples/EditorWindows/Native/bin/Release/net10.0/extension.json` using the steps below. Open **Guides → Timeline** and toggle **Selected clips only**. Select a clip and click **50 %** in its transform Inspector. This uses the host field and undo history. Switch the card to its standard form to hide the custom drawer. The example runs without project script trust.

Compile a .NET 10 class library against the matching NanoVideo Desktop and Avalonia assemblies. Use the public [desktop registry](../src/NanoVideo.Desktop/Extensions/DesktopExtensionRegistry.cs) for windows, commands, Inspectors, field drawers and local styles. Return your own compiled `UserControl` with templates and code-behind. A window receives [DesktopEditorContext](../src/NanoVideo.Desktop/Extensions/DesktopEditorContext.cs) with snapshot, selection, open, close, history and edit services. Dispose subscriptions when the control or extension closes.

```csharp
using Avalonia.Controls;
using NanoVideo.Desktop.Extensions;

namespace Guides;

public sealed class Extension : IDesktopExtension
{
    public void Register(DesktopExtensionRegistry registry)
    {
        registry.RegisterWindow("guides", "Guides/Timeline", context =>
            new TextBlock { Text = context.Snapshot().TimelineName });
    }

    public void Dispose()
    {
    }
}
```

Place `extension.json` beside the assembly. Set the Avalonia version to the host version and list any additional managed DLL filenames in `Dependencies`. Keep these files together in one directory.

```json
{
  "Id": "sample.guides",
  "Version": "1.0",
  "ApiVersion": 1,
  "AvaloniaVersion": "12.1.6",
  "Assembly": "Guides.dll",
  "EntryType": "Guides.Extension",
  "Dependencies": []
}
```

Choose **Edit → Desktop extensions → Install manifest**. Review the identity, version and SHA-256 digest before selecting **Authorize and enable**. An authorized extension has full access to the desktop process. Installation copies listed files to the local settings directory. Project trust and extension grants are independent. Importing a project or package, the CLI and export do not activate native plugins. Changed bytes require a fresh grant. Disable removes registrations and closes windows. Restart the application to release any remaining native state. Set `NANOVIDEO_SKIP_EXTENSIONS=1` at startup to skip all installed extensions for that launch.
