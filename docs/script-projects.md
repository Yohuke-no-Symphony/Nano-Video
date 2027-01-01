# Edit scripts in the workbench and an IDE

English · [简体中文](script-projects.zh-CN.md)

The workbench and IDE share source files anywhere under `Assets/`. Organize by shot, scene or function. Multiple effect graphs and subgraphs can share a script. Graph files hold nodes and connections. Each timeline effect instance stores its own bounds, parameters and sampling sources. The workbench includes a C# compiler. External IDE builds require the .NET 10 SDK.

## Choose the script role

| Goal | Entry | Example |
| --- | --- | --- |
| Add adjustable behavior to a clip, track or group | Create a live component with `[AddComponentMenu]`. Use Add Component or drop the script | [Pulse.cs](../templates/NightVoyage/Assets/Pulse.cs) connects `energy` to a music source, uses manual amplitude `gain` and supplies `light` to drivers |
| Compute or draw in a graph | Create a compute or drawing script, declare a `[NodeMenu]` entry and ports, then add to a graph | Spectrum glow below. Runtime materials, textures and styles also follow [dependency collection rules](materials-and-styles.md#graphs-and-scripts) |
| Batch-generate editable content from the current project | Create an editor tool with `[EditorTool]` and run it through Code → Project Editor Tools | [Chapters.cs](../templates/NightVoyage/Assets/Chapters.cs) generates titles and entrance animations for 12 chapters |
| Keep a tool open or customize Inspector controls | Register an editor window in `Assets/Editor/` | [Editor windows and project plug-ins](editor-windows.md) |

Component `Evaluate(FrameContext frame, ComponentInputs inputs)` sets outputs from the frame and declared inputs. Compute from inputs and time independently of previous calls to reproduce results during backward scrubbing and offline export. Keep input and output IDs when renaming labels so existing instances still match.

Editor tool `Plan(EditorSnapshot snapshot, EditorSelection selection)` returns an [EditorChangeSet](../src/NanoVideo.Core/Scripting/EditorChangeSet.cs) that can add tracks and clips, replace text or append bindings. See the [asset database API](asset-database.md) for queries, navigation and separate asset edits. For timeline changes the workbench previews the edits and resulting picture. Confirmation commits one undoable batch only while the project still matches the preview. Tools are unavailable during playback or export in this window. Cancellation discards proposed timeline changes. Review C# scripts first. Workers run with current user permissions and cancellation cannot reverse file or network operations performed by the script itself.

## Customize a component inspector

The workbench generates fields from static declarations. Viewing, selecting or dragging a script grants no execution rights. Add these properties to an existing `[AddComponentMenu]` type. Existing `[ComponentMenu]` declarations remain valid. Declare one menu entry per class.

```csharp
[Input("offset", "偏移", 24, Group = "布局", Order = 1, Unit = "px"), Range(0, 500)]
public double Offset { get; set; }

[Input("style", "标题样式", Group = "布局", Order = 2, ObjectKind = ComponentObjectKind.TextStyle)]
public Guid Style { get; set; }

[Output("position", "位置", Unit = "px")]
public double Position { get; private set; }
```

Inputs with matching `Group` share a collapsible section. Outputs group separately. Smaller `Order` values come first with ties in declaration order. `Unit` affects display only and `Range` constrains values. Colors use `uint` and vectors use `NanoVideo.Core.Projects.Vector2` and `NanoVideo.Core.Projects.Vector3`. Preserve IDs in the first argument when changing names, groups or order to keep links.

`[Input]` properties of type `double`, `Vector2` or `Vector3` support keyframes. The timeline stores curves per instance and input ID. `Evaluate` reads the current frame value. Vector axes share key times. After music binding, the link button shows the source. Choose Manual and Keyframes there to edit curves again.

C# component scalar inputs currently use `double`. Round to integers as appropriate during evaluation. For example, convert `[Input("count", "数量", 1)] public double Count { get; set; }` with `(int)Math.Round(Count)`.

Restrict `Guid` references through [ComponentObjectKind](../src/NanoVideo.Scripting/ComponentObjectKind.cs). Drop a project `.nvstyle` on the example's title style field. Images and materials are rejected. Unspecified types default to `Any`. Inspector and frame evaluation both check reference types. Jump to declaration errors from Console. See [Runtime logs](scripting.md#runtime-logs) for frame inputs, outputs and debugger attachment.

## Check dependencies on attachment

- `[DisallowMultipleComponent]` permits one instance of that type per host. Applied to a base class, all derived components share a slot. Disabled components still occupy it.
- `[RequireComponent(typeof(Title))]` adds the required project component on attachment. `[RequireComponent("TextMotion")]` requires text motion and creates text content on an empty clip. Conflicting content, dependency cycles or duplicate attachment fail the entire operation. Remove references before removing a component.
- Content replacement disables components that lose dependencies while preserving parameters. Restore original content and reenable components in dependency order.
- `[CustomEditor(typeof(Title), true)]` registers an inspector type at compilation. Its second argument allows derived classes to inherit it. Query `ComponentSchema.CustomEditorType`. After authorization a dedicated worker executes `IInspectorEditor.Build`. The workbench validates returned layout and button edits. See [Inspector API](inspector-api.md) for Booleans, lists, visibility conditions, presets and built-in component drawers.

## Restore state across frames

For history such as acceleration or accumulated values, implement [IStatefulComponent](../src/NanoVideo.Core/Scripting/IStatefulComponent.cs). This script integrates velocity into a bindable position.

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("运动/位移积分")]
[SimulationRate(120)]
public sealed class Integrator : IStatefulComponent
{
    [Input("speed", "速度", 80, Unit = "px/s")]
    public double Speed { get; set; }

    [Output("position", "位置", Unit = "px")]
    public double Position { get; private set; }

    private double distance;

    public void Initialize(FrameContext frame, ComponentInputs inputs) => distance = 0;

    public void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds)
    {
        distance += Speed * deltaSeconds;
    }

    public byte[] CaptureState() => BitConverter.GetBytes(distance);
    public void RestoreState(ReadOnlySpan<byte> state) => distance = BitConverter.ToDouble(state);
    public void Evaluate(FrameContext frame, ComponentInputs inputs) => Position = distance;
}
```

1. Read starting inputs at initialization. Run `Advance` at `SimulationRate` using curves and other inputs at each step's end. The default is 60 steps per second. For fractional rates use `[SimulationRate(24000, 1001)]`.
2. `CaptureState` should include everything required for the next step, including custom random generator progress. After scrubbing backward or worker recovery, call `RestoreState` on a new instance and continue. Preview and export may have different frame rates.
3. `Evaluate` reads the most recent completed fixed step and outputs at display-frame time. Keep history updates out of it. Repeated reads, backward scrubbing and segmented export should agree.

State is isolated by compiled version, host, component and nested instance path. Trimming preserves the original local start. Exporting a range resets it only when restarting animation. Parameter or key changes trigger recalculation. State caches accelerate replay and can be rebuilt from initial state. Avoid static fields, external files or current system time for simulation state.

## Copy scripts and share helpers

When copying complete C# types in Project, the workbench gives the copied batch a separate namespace and preserves originals. Consider a drawing script using `Catalog.Title` in the same namespace.

- Copying only the drawing script keeps the original `Catalog` reference. You may see a fully qualified name such as `global::NanoVideo.ProjectScripts.Catalog`. Helper edits affect both versions.
- For independent title styles, select the drawing script, helper declaring `Catalog` and style asset together. Copies use the new helper and recognizable style IDs. Check via View References on the style.

Copying analyzes source without executing scripts. Resolve compilation errors first if names cannot be resolved. Dynamic runtime selections require [explicit declarations](materials-and-styles.md#graphs-and-scripts).

## Write C# in the built-in editor

Set the default namespace for new scripts in Edit → Project Settings → General, for example `MyShow.Scripts`. The default is `NanoVideo.ProjectScripts`. The workbench synchronizes the IDE project's `RootNamespace` while preserving namespaces in existing files. New compute and drawing scripts start at `ComputeNode` and `DrawNode` respectively and append numbers on collisions, such as `ComputeNode2`.

Type `using System.` to choose a child namespace. Imported types and visible classes from other project files have completion. Press Ctrl+Space or ⌘+Space to trigger it manually and Enter to accept. Coloring follows the current draft. Unused `using` directives dim. Reference errors mark the affected names. Click diagnostics at the bottom to navigate to the file and location. Checking and completion also work in safe mode.

## Make glow follow the spectrum

1. Select a writable folder in Project and choose Create → C# Script → C# Drawing. Right-click the file and choose Open With → Built-in Editor. Replace its contents with the complete class below.
2. Pause typing to let the workbench save and compile the project. Once checks pass, choose Create → Node Graph → New Generator Graph. Right-click the canvas and select 舞台 → 频谱光晕 (Stage → Spectrum Glow), or right-click the script and add it to the graph.
3. Connect Audio Input to Dual-Window Spectrum and its series output to the script's Spectrum. Wire Glow to Picture Output. For an existing background, use Layer Composite with background below and glow in front.
4. Drag audio onto the timeline and the generator graph onto a separate visual track. Select the effect clip and bind Audio Input to the audio track in properties. After reviewing the full project for trust, choose Code → Allow This Run and scrub. A disconnected spectrum shows a small light.

```csharp
using System;
using System.Linq;
using NanoVideo.Core.Frames;
using NanoVideo.Scripting;

namespace MyShow;

[NodeMenu("舞台/频谱光晕")]
public sealed class Glow
{
    [Input("series", "频谱")]
    public float[] Spectrum { get; set; } = [];

    [Output("layer", "光晕")]
    public DrawCommand[] Layer { get; set; } = [];

    public void Evaluate(FrameContext frame)
    {
        var x = frame.CanvasWidth * frame.Anchor.X;
        var y = frame.CanvasHeight * frame.Anchor.Y;
        var peak = Spectrum.Length == 0 ? 0f : Math.Clamp(Spectrum.Max(), 0f, 1f);
        var radius = Math.Min(frame.CanvasWidth, frame.CanvasHeight) * (0.05f + 0.2f * peak);
        var tint = frame.Chapter.Index == 1 ? 0xFFFFB860u : 0xFF73D8C1u;
        Layer =
        [
            new DrawCommand(x - radius, y - radius, 2 * radius, 2 * radius, 0xFFFFFFFF)
            {
                Shape = ShapeKind.Ellipse,
                Gradient = new RadialGradient([tint, tint & 0x00FFFFFFu], [0f, 1f]),
                Additive = true
            }
        ];
    }
}
```

Adjust X and Y focus on an image or video clip and choose that visual track as the generator instance's focus source. The script reads transformed focus through `frame.Anchor`, defaulting to the center when unbound. Chapter markers are independent of cuts. The example uses warm colors starting at the second chapter marker and restores original colors at the next chapter. See [Script API](scripting.md) for port, time and gradient rules.

## Organize and reuse files

- `[NodeMenu("舞台/频谱光晕")]` specifies menu hierarchy. Class, file and display names are independent. Each C# file may provide at most one annotated node class. Nodes need a public parameterless constructor, a public instance method `void Evaluate(FrameContext frame)` and at least one output.
- Define shared functions, interfaces, base classes, generics, structs and enums in the same project. Unannotated classes participate in compilation only. Put helpers in `Assets/Shared/` and reference their namespace from several nodes.
- Script edits update referencing nodes. Stable port IDs preserve connections. Remove references from all effect graphs and subgraphs before deleting scripts.
- Right-click a script and choose Export Script for a standalone `.cs` or `.hlsl` file. Select a destination directory and choose Code → Import Script to create a project copy. Transfer any helpers too. Rename namespaces or classes if copies declare the same type.
- The workbench opens v1 projects only. Copy `.nvproj` and `Assets/` together, including timelines, graph files, scripts, materials, text styles, fonts and matching `.meta` files. Also deliver `versions/` containing variant and output dependencies.

## Assembly definitions and references

Without an assembly definition, existing scripts continue to use `NanoVideo.Project`. Choose Create → C# Script → Assembly definition to group the current folder and its descendants. A nested definition takes precedence. Choose Assembly reference in another folder to assign it to the same assembly. Each folder accepts one `.asmdef` or `.asmref`. Use Inspector to select references, editor-only scope and automatic references. Apply publishes the draft. Revert restores the saved values.

```json
{
  "name": "Show.Effects",
  "references": ["Show.Common"],
  "includePlatforms": [],
  "autoReferenced": true,
  "overrideReferences": true,
  "precompiledReferences": ["Palette.dll"]
}
```

This example assumes a `Show.Common` assembly and a managed `Palette.dll` under `Assets/`. Remove those entries when unused. Project dependencies accept names or `GUID:<asset-guid>`. The Inspector writes stable GUIDs. An `.asmref` can contain `{"reference":"Show.Effects"}`. A definition with `"includePlatforms":["Editor"]` is excluded from runtime and export. The default assembly references definitions with `autoReferenced` enabled. Named assemblies declare their references explicitly. Runtime-to-editor references, ambiguous DLL names and cycles produce errors. Review binaries and scripts before authorizing execution.

The IDE solution uses a separate SDK project per assembly and matching project references. The internal build uses source snapshots and the same ownership rules. You can point an IDE at the bundled SDK or install a compatible .NET 10 SDK separately. See [project plugin libraries](plugin-libraries.md) for platform selection, automatic DLL references, native calls and Avalonia tools.

## Edit with Rider or another IDE

1. On creation or opening, the workbench maintains matching `.sln` and `.csproj` beside `.nvproj`. Double-click scripts to open an external IDE by default or use Code → Open Script Project in IDE for the solution. Configure editors or switch to the built-in one in Edit → Preferences → External Tools. Failed external launches show a reason and try opening internally.
2. Edit `.cs`, `.hlsl` and `.hlsli` anywhere under `Assets/`. Refresh is automatic by default and runs again on window activation. Successful compilation updates editor and node ports. Authorized C# component and node candidates must also prepare and evaluate the current preview frame before replacing the last working version. Unsaved internal drafts defer automatic refresh.
3. Moving scripts in Project preserves IDs and adjusts relative HLSL `#include` paths. External moves require moving the matching `.meta` and updating relative paths yourself. Without `.meta`, source digests can recover identity only with a unique old-to-new path match.
4. For manual refresh select Manual under Asset Refresh in Edit → Preferences → General. Press Ctrl+R (⌘R on macOS), choose Assets → Refresh Assets or click refresh in Project.

`.csproj` lists compilation files explicitly and references `nv-core.dll`, `nv-builtins.dll` and `nv-scripting.dll` under `Caches/IDE/Lib/`. The IDE sync manifest, build output and intermediate files live under `Caches/IDE/`. When upgrading, NanoVideo moves the sync state and removes old reference copies only if their hashes still match and no other project might share them. Existing root-level `bin/` and `obj/` directories are left intact. `.hlsl` and `.hlsli` open with the solution as `None` items handled by NanoVideo's [shader backend](hlsl.md). NuGet dependencies manually added in the IDE do not load automatically.

For projects with [editor AXAML](editor-windows.md), the workbench also supplies local Avalonia and `nv-editor-markup` references for design-time analysis. Rider can resolve tags such as `nv:PropertyField` and properties such as `Button.Icon` without a NuGet restore for Avalonia. AXAML stays a `None` item. The workbench validates and loads the markup, and script builds exclude the design-time references.

## Diagnostics, conflicts and trust

| Issue | Action |
| --- | --- |
| Compilation failure | Locate file, line and column in Console or editor diagnostics. The erroneous draft is already on disk. C# rebuilds affected assemblies and their consumers. HLSL failures block dependent timelines only. Trusted preview can use a previous successful build when available. Fix errors affecting the target before export |
| Workbench and IDE both changed | Back up both versions outside the project. Merge manually, align editor and disk, then refresh. External conflicts detected during save or undo stop writes |
| Missing file | Restore the original path and refresh. Missing helpers can break compilation across the project |
| Manually edited IDE project | The workbench keeps changes and reports the sync failure in Console → History. Source refresh still works. Choose Code → Regenerate IDE Project Files. After confirmation the workbench creates timestamped `.bak` copies of existing `.sln` and `.csproj`, then rebuilds them |

Open unfamiliar projects in safe mode and inspect all scripts first. Trust and Open grants access for this session only. Remembering trust locally records the project path and covers future IDE or Git changes. Workers have current user file and network permissions. Recheck origins on external script import. Clear authorization via Code → Stop and Revoke Trust.

## Command line

Daily editing requires no commands. To generate and verify a script project, save first. The first command creates solution and project files and prints the absolute `.csproj` path.

```sh
nano-video --script-project "工程/画面.nvproj"
dotnet build "工程/画面.sln" -c Release
```

For source builds run `dotnet run --project src/NanoVideo.Desktop -c Release -- --script-project "工程/画面.nvproj"` from the repository root. When exporting projects with C# or custom HLSL, append `--trust-code` to `--export` only after review. See [Export](export.md).
