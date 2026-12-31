# Edit project and built-in components through the Inspector API

English · [简体中文](inspector-api.zh-CN.md)

Save each C# example under `Assets/` with the indicated filename, then select 动画 / 脉冲 (Animation / Pulse) in Add Component. Attach components to clips, tracks or groups. Each instance stores its own inputs. Link `energy` to a music output and drive the picture with `light`. Viewing ordinary fields and using presets requires no script execution. Custom layouts, buttons and picture evaluation require trusting the current project.

[Editor windows and desktop extensions](editor-windows.md) describes AXAML layouts, field slots and local styles.

See [video time](video-time.md) for typed durations and [component sources](component-sources.md) for track, clip and media inputs.

## Start with field declarations

Define the enum in `PulseMode.cs`. Members persist by name, preserving existing selections after reordering.

```csharp
public enum PulseMode
{
    Direct,
    Custom
}
```

Define reusable inputs in `PulsePart.cs`. Only properties declared with `[Input]` persist. Serializable types require a public parameterless constructor and cannot recursively contain themselves.

```csharp
using System;
using NanoVideo.Scripting;

[Serializable]
public sealed class PulsePart
{
    [Input("weight", "权重", 1), Range(0, 1)]
    public double Weight { get; set; }

    [Input("caption", "备注", "新段落")]
    public string Caption { get; set; } = "";
}
```

Save the live component as `PulseSignal.cs`. Pulse amplitude defaults to 0.36. Change it to 0.38 and click the adjacent reset icon to clear the manual override while keeping curves and music links. Presets set manual values. Existing animation or music drivers still affect final output.

```csharp
using System;
using System.Collections.Generic;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("动画/脉冲")]
public sealed class PulseSignal
{
    [Input("energy", "音量", 0, Group = "强度"), Range(0, 1)]
    public double Energy { get; set; }

    [Input("gain", "起伏幅度", 0.36, Group = "强度"), Range(0, 1)]
    [Preset("柔和", 0.18), Preset("标准", 0.36), Preset("强烈", 0.82)]
    public double Gain { get; set; }

    [Input("enabled", "启用分段", true), HorizontalGroup("分段")]
    public bool UseParts { get; set; }

    [Input("mode", "模式", PulseMode.Direct), HorizontalGroup("分段")]
    public PulseMode Mode { get; set; }

    [Input("parts", "分段"), ShowIf(nameof(UseParts)), EnableIf(nameof(Mode), PulseMode.Custom)]
    public List<PulsePart> Parts { get; set; } = [];

    [Input("offset", "偏移", 0, 0, 0, Unit = "px")]
    public Vector3 Offset { get; set; }

    [Input("texture", "贴图", ObjectKind = ComponentObjectKind.Texture, Thumbnail = true)]
    public Guid Texture { get; set; }

    [Output("light", "亮度")]
    public double Light { get; private set; }

    [Button("切换到自定义模式")]
    public void EnableParts()
    {
        UseParts = true;
        Mode = PulseMode.Custom;
    }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        var weight = UseParts && Mode == PulseMode.Custom && Parts.Count > 0 ? Parts[0].Weight : 1;
        Light = Energy * Gain * weight;
    }
}
```

| Declaration | Field behavior |
| --- | --- |
| `double`, `Vector2`, `Vector3`, `uint` | Inputs and outputs. Vectors come from `NanoVideo.Core.Projects`. Colors use ARGB `uint` such as `0xff336699u`. Numbers and vectors support keys. Vector components share time |
| `Guid`, `float[]` | Object references and sample sequences respectively. `ObjectKind` restricts tracks, clips or assets. Image, video and material selectors show thumbnails by default. Set `Thumbnail = false` to hide |
| `bool`, enums, `string` | Checkbox, options or text. Pass defaults as the third `[Input]` argument. Otherwise use `false`, the first member or an empty string respectively |
| `[Serializable]` classes or structs, `List<T>`, one-dimensional arrays | Nesting supported. Add, move up, move down or remove in Inspector. Only deletion removes an element's bindings and keys |
| `Group`, `Order`, `HorizontalGroup` | Group fields into collapsible sections sorted by ascending `Order`. Matching horizontal groups share a row within a section |
| `Range`, `Unit` | Check each numeric component separately. Units affect display only |
| `ShowIf`, `EnableIf` | Read same-level manual inputs or defaults of Boolean, enum, string or numeric types. An omitted Boolean comparison means `true`. Compilation resolves `nameof` members and checks dependency cycles |
| `Preset`, `Button` | Presets accept numbers, Booleans, enums and text. Button methods must be public synchronous parameterless instance methods returning `void`. Buttons edit existing values. Use list controls for structural changes |

`ComponentObjectKind.Texture` accepts images and video. For still images only, use `[Input("texture", "贴图", ObjectKind = ComponentObjectKind.Image)]` and keep the property a `Guid`. The selector filters candidates and rejects dragged videos. Omitted `ObjectKind` defaults to `Any`. See [ComponentObjectKind](../src/NanoVideo.Scripting/ComponentObjectKind.cs).

The first input argument is its stable key. Preserve it when renaming display labels or C# properties. List reordering preserves element GUIDs, moving input paths, keys, music bindings and references with them. Incompatible declarations prompt review of existing data. Switching scripts also triggers recursive field structure checks.

## Adjust one instance

Save `PulseInspector.cs` in the same project. Implement [IInspectorEditor](../src/NanoVideo.Scripting/IInspectorEditor.cs) to use [InspectorContext](../src/NanoVideo.Scripting/InspectorContext.cs) in `Build` for arranging fields, setting read-only state, reading manual values and declaring actions. Unarranged inputs retain default controls. One click updates both fields in one undoable edit.

```csharp
using NanoVideo.Scripting;

[CustomEditor(typeof(PulseSignal))]
public sealed class PulseInspector : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Field("gain", "呼吸强度", group: "强度");
        ui.Field("energy", "输入音量", group: "强度");
        if (ui.Button("gentle", "低强度直通"))
        {
            ui.Set("gain", 0.18);
            ui.Set("mode", nameof(PulseMode.Direct));
        }
    }
}
```

- `ui.InstanceId` and `ui.OwnerId` identify component and host. `ui.Read(key)` returns [InspectorValue](../src/NanoVideo.Scripting/InspectorValue.cs). Read `Number` for numbers, vectors and colors, `Literal` for text, enums and Booleans, `Reference` for references and `Series` for sequences.
- `ui.Button(id, label)` returns `false` during layout and `true` only when `Build` runs again after that button is clicked. Place `Set` in that branch. For references and series pass `new InspectorValue(Reference: id)` or `new InspectorValue(Series: samples)`.
- `[CustomEditor(typeof(BaseComponent), true)]` covers derived components. Built-in effects share `EffectInstance`. Target one role with `[CustomEditor(EffectRole.PositionMotion)]`. Built-in transforms use `typeof(ClipTransform)`.
- Use buttons for linked changes within the current object. Use [EditorTool](script-projects.md#choose-the-script-role) for batches across clips or tracks.

## Reuse a field drawer

Save `UnitIntervalDrawer.cs` in the project. This drawer handles opacity on clip and track transforms and each list weight. It also works on built-in effect parameters with the same range.

```csharp
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

[PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity))]
[PropertyDrawer(typeof(PulsePart), nameof(PulsePart.Weight))]
public sealed class UnitIntervalDrawer : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Default();
        if (ui.Button("half", "设为一半"))
        {
            ui.Set(ui.Property!, 0.5);
        }
    }
}
```

`ui.Property` gives the current field's full stable path. `ui.Keys` contains only that field and its children. `ui.Default()` uses standard controls without recursively invoking the drawer. Target built-in parameters with `[PropertyDrawer(EffectRole.PositionMotion, "Frequency")]`. Matching checks specific fields, attributes, exact value types and then the nearest base class allowing inheritance. For example, `[PropertyDrawer(typeof(RangeAttribute))]` handles fields with range attributes. Duplicate target registrations produce source diagnostics.

## Inspect and batch edit

MCP `get_properties` returns field paths, manual values, enum candidates and writability. A list's `manual` is its ordered element IDs. For this `apply_edits` example, replace `objectId` in `operations` with a component instance ID and choose an unused ID for insertion. Element IDs in paths use 32 digits without hyphens.

```json
[
  { "op": "property_set", "objectId": "52fb6131-2c90-4ed2-a0f6-736d0cb664af", "field": "mode", "value": "Custom" },
  { "op": "property_set", "objectId": "52fb6131-2c90-4ed2-a0f6-736d0cb664af", "field": "parts", "value": { "action": "insert", "id": "ae06dab2-26bc-47cf-b2be-a6680caf6403" } },
  { "op": "property_set", "objectId": "52fb6131-2c90-4ed2-a0f6-736d0cb664af", "field": "parts/ae06dab226bc47cfb2bea6680caf6403/weight", "value": 0.65 }
]
```

`move` requires `id` and a zero-based target `index`. `remove` needs only `id`. List `mode: "inherit"` resets manual inputs on existing elements while preserving order, keys and bindings. Edit nested precompositions through published parameters. Locked tracks, type errors or invalid paths reject the entire batch.

## Timeline variables and composition inputs

Bind a component input by its full stable path, including list element IDs. A bound field follows the timeline variable. Its original value, keys and drivers become active again when you unbind it. Use [MCP blackboard commands](mcp-tools.md#reuse-a-timeline-as-an-overlay) to inspect or edit these bindings.

A running component reads its current composition instance through `FrameContext.Blackboard`. For example, `frame.Blackboard.TryGetNumber("Gain", out var gain)` returns false for a missing or differently typed entry. The typed readers also accept a variable GUID, which survives renaming. Use `TryGetAsset` to obtain the project ID for a media or font input.

Editor tools receive `EditorSnapshot.Variables`, `VariableBindings` and `AlignmentMarkerId`. Each composition clip exposes its public declarations through `EditorClip.Inputs` and manual overrides through `BlackboardInputs`. Save the following example as `SetCaption.cs`. It proposes a caption for each selected instance that exposes a string called Caption. Review the proposed changes before applying them.

```csharp
using System;
using System.Linq;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[EditorTool("Titles/Set caption")]
public sealed class SetCaption
{
    public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
    {
        var changes = snapshot.CreateChangeSet();
        foreach (var clip in snapshot.Clips.Where(c => selection.ClipIds.Contains(c.Id)))
        {
            var input = clip.Inputs.FirstOrDefault(v => v.Name == "Caption" && v.Kind == BlackboardKind.String);
            if (input is not null)
            {
                changes.Blackboard.SetInput(clip.Id, input.Id, new() { Text = "Opening" });
            }
        }
        return changes.Build();
    }
}
```

`changes.Blackboard` supports `Add`, `Update`, `Remove`, `Bind`, `Unbind` and `SetInput`. Use a `TimelineVariable` with a fresh GUID when adding a definition. Pass its ID and a `CompositionAddress` to bind one or more compatible targets. Pass `null` to `SetInput` to inherit a default. The host validates each ordered operation in `EditorChangeSet.BlackboardEdits` and applies a confirmed proposal to one timeline history. Submit asset operations separately.

## Authorization, refresh and recovery

- Static analysis reads declarations only. Layouts and buttons run in a dedicated worker separate from preview and export. Project code still has the user's file and network privileges. Review its source first.
- Commit results only when registration, revision, authorization and bindings still match. Discard stale results after closure, collapse or selection change. Standard forms remain usable after exceptions, timeouts or out-of-range proposals. Expand a card and use its header's “…” menu to choose the default or custom form. Switching forms preserves component data.
- `Build` stays outside per-frame evaluation. Current frame debugging reads completed frames. See [Script runtime](scripting.md#component-preparation-and-disposal) for resources, state snapshots and disposal.
- Trusted preview switches during hot reload only after a candidate is ready and successfully evaluates the current frame. Failure preserves drafts and, when available, the last successful preview. Current-version export is blocked until fixed. Alternatively select a frozen working version explicitly.

## Validate the examples

[Documentation regression tests](../Tests/NanoVideo.Scripting.Tests/InspectorDocumentationTests.cs) compile the C# examples on this page directly. A [native window probe](../Tests/NanoVideo.Desktop.Ui.Tests/NativeInspectorExample.cs) opens the same examples in a temporary project and invokes Set Half on a built-in transform and a list. Expect opacity 0.5, input volume 1, breathing amplitude 0.18, first weight 0.5 and live brightness 0.09.

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:1 -p:NanoVideoVariantProbe=true
output=$(mktemp -d)
dotnet "$ui/bin/VariantProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll" "$output" --inspector-api
printf '%s\n' "$output"
```
