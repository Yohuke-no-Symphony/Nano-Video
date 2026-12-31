# Start with a title

English · [简体中文](materials-and-styles.zh-CN.md)

Create a folder in Project and keep a shot's timeline, opening text style, material and textures together. Extensions determine file type. Move files between folders directly in the panel. In the system file manager, move the matching `.meta` too. Check media and fonts before delivery across projects. See [Workbench](workbench.md).

## Adjust text

1. On an empty clip, open the source picker in primary content and select **Built-in → Text**. Open Styles from View. Text Style is optional. Drag a TTF, OTF, TTC or OTC file into Project, then drag that asset to Project font or select it with the round button. Choosing another file starts at face 0. Choosing the same file keeps the current index.
2. Select text in the body field before changing color, bold or italic. Selection expands to complete combining sequences and emoji. Wrapping, margins, alignment and reference dimensions always affect the paragraph. Character reveal lays out the full paragraph first so visible characters stay on their lines.
3. **B, I, U, S** toggle bold, italic, underline and strikethrough. A highlighted background indicates on and a corner dash indicates mixed selection. Use Left or Right to choose a button and Space to toggle. Unequal values display as mixed. A batch change edits just that field with one undo.
4. Use Save As in the Inspector header menu to create a `.nvstyle` file. Assigning it through a reference field, the Project menu or a drop onto a timeline text clip links that file. Click the file in Project to edit all clips that follow it. Check the filename at the top first.
5. Choose a paragraph anchor on the nine-point grid or focus it and use arrow keys. The adjacent name indicates position in the layout box. Even with one character selected, anchoring affects the paragraph. Mixed anchors in multiple selection leave all nine points unselected.
6. A local size of 96 px stays at 96 px when you switch from a 72 px style to a 48 px style. Revert that field to follow the current 48 px size. **Revert all overrides** acts on the current selection or the paragraph. Selected characters inherit the paragraph, and the paragraph inherits the linked style. Paragraph resets preserve character formatting. The font and its face index revert together. Clearing the style link preserves the current appearance.

NanoVideo uses Noto Sans SC by default and also offers Noto Serif SC. The first reference copies the bundled file to `Assets/` with its own `.meta`. Keep both when moving the font. An old family name alone no longer selects a system font. Import the file and assign it to the affected text or style.

Clips, precompositions, templates, built-in effects and script drawing commands share the same font resolver. Missing characters try bundled Sans SC, then Serif SC. Console identifies missing references, invalid faces and unsupported characters. Preview can use a fallback while you repair a broken reference. Export verifies the frozen files and fails on unresolved references, invalid faces or characters still missing.

## Give words their own timing

Select a single text clip and select a range in its body field. The text timing controls in Styles and Inspector show the selected text and its start and end in seconds. Both values refer to the untrimmed text source. The same controls work in a pinned Inspector.

1. Set the two times and choose **Set / merge**. Touching an existing group includes the entire group. A merge keeps the first group's motion. Leave a time gap to hold the preceding pose.
2. Place the caret between two characters in a group and choose **Split at caret**. The two durations follow the number of complete text elements on each side. Edit the resulting times to match a nonuniform rhythm.
3. **Clear** removes timing from the selected groups and keeps their text. Use Undo to restore them. A text edit preserves ranges it can still identify. If a replacement erases a boundary between groups, the panel reports the lost timing.

Click **Open cue editor** to keep one clip in a separate window. Drag the ruler to seek. Scroll over the lane to zoom, middle-drag or Shift-scroll to pan and use Fit to return to the source extent. Enable **Waveform** to choose an audio track from this timeline. Drag a block to move it or Shift-click another block to move a range while preserving pauses. Drag either edge to resize. **Link edges** rolls touching boundaries together. Turn it off to create a pause. **Snap to playhead** attracts nearby edges. Each drag commits one undo step on release. Escape cancels the drag.

Select a cue to inspect the duration, motion group and opacity over its normalized progress. The plus button copies the group and assigns the new group to the selection. See [Text timing in components, graphs and shaders](text-timing.md) for runtime access and per-word masks.

Each `TextCue` in `TextLayer.Timing` addresses a UTF-16 start and length. Ranges must end on grapheme boundaries, be ordered and have positive, nonoverlapping durations. An editor window can read `EditorClip.Timing` and submit `EditorTimingChange` entries in `EditorChangeSet.TimingChanges`. If the same edit replaces the text, the ranges refer to the new string. See [Editor windows](editor-windows.md).

The default fade takes the first quarter of the cue. For custom animation, `TextCue.Motion` selects a zero-based group in `TextLayer.CueMotions`. Key times run from 0 to 1 within the cue. Use vector curves for `Offset` and `Scale`, and scalar curves for `Rotation` in degrees and `Opacity`. End poses hold outside the interval. Untimed text keeps its ordinary layout and effects. Shaped clusters, including ligatures, sample their logical source offset. Body rendering and text-outline particles share this motion. Splitting, trimming and stretching a clip preserve the original cue seconds.

## Drag references from Project

Select an object in Inspector, then drag a file from Project onto a field. Inspector keeps the original object visible while hovering. Release after checking feedback or move out to cancel. Right-click an assigned field and locate the object in Project. To compare objects, pin one in a new Inspector and select another. Dropping into the pinned window changes only its object.

| Field | File | Effect |
| --- | --- | --- |
| Clip asset | Matching media | Replace this clip's source |
| Text style | `.nvstyle` | Link the file and preserve local overrides when switching styles |
| Effect graph or material instance | `.nvgraph` or `.nvmat` with matching purpose | Replace graph or material and retain compatible inputs and overrides |
| Material shader or individual pass | Project `.hlsl` | Change main or per-pass shader. Individual passes can restore inheritance |
| Ordinary material file texture | Image or video | Change the material for every inheriting instance. Check reference count in material Inspector first |
| Ordinary clip effect texture | Image or video | Override this instance, even when dropping the source file again. Choose the first item to follow the material |
| Project font | TTF, OTF, TTC or OTC | Choose a file and, for a collection, a zero-based face index |
| Music source or effect audio input | Audio or video with sound | Whole files only. Music sources also accept MIDI. Replacement clears corrected beats |
| Node property | Matching media, material, node script or subgraph | Update the draft, then apply to write the node |
| Precomposition source | Eligible `.nvtimeline` | Link the selected precomposition clip to another timeline |
| Published precomposition field | Matching media or project font | Override this instance only. Reset to inherit |
| Live component script | C# component with compatible input and output IDs and types | Preserve instance, parameters, keys and bindings. Replacement grants no execution permission |
| Live component object | Declared media, material, style or font | Bind to the `Guid` input. Select tracks and clips from the dropdown |

Gradients, curves and slots reading previous steps have dedicated editors. To use part of a video, place the range on the timeline first and select it in a clip-compatible input. Offline files, locked objects, cross-project drops and circular references are rejected.

## Add a filter to the title

Create and save an HLSL filter in the title folder, create a material from the shader and double-click `.nvmat` to preview. Apply it to the title clip and adjust instance parameters in Inspector. For a group, apply to the group or place an adjustment layer above the intended picture.

The material slot stays on the component. Locate Material Instance beside it expands the corresponding panel below the component list. Each component using a material directly gets an independent instance panel even when sharing a file. Use “…” to edit or locate the shared material or restore inherited values.

This filter scales source colors. Compiler optimization limits reflection to variables actually used.

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
float2 resolution;

// @group "Tint"
// @range "Intensity" min=0 max=1 default=0.5
float Intensity;
// @color "Color" default=#66CCFF
float4 Tone;
// @vector2 "Offset" default=(0,0)
float2 Offset;

float4 PSMain(float4 pos : SV_Position) : SV_Target
{
    float4 pixel = inputLayer.Sample(linearSampler, (pos.xy + Offset) / resolution);
    pixel.rgb *= lerp(float3(1, 1, 1), Tone.rgb, saturate(Intensity * Tone.a));
    return pixel;
}
```

| Declaration | UI and runtime |
| --- | --- |
| `// @toggle "Enabled" default=true` | Checkbox toggles a number |
| `// @enum "Mode" options=(Soft,Clear,Vivid) default=1` | Option indices start at 0 |
| `// @texture "Noise"` and `Texture2D<float4> Noise` | Image or video. Choose linear or point sampling and clamp, repeat or mirror addressing |
| `float4 Noise_ST` | Panel exposes tiling and offset. Sample with `uv * Noise_ST.xy + Noise_ST.zw`, default `(1,1,0,0)` |
| `// @gradient "Gradient"` or `// @curve "Mapping"` with `Texture2D<float4>` | Material generates a 256 × 1 lookup table. Sample X from 0 to 1 and Y at 0.5. Read curves from red |
| `// @hide` | Hide code-supplied parameters. Read-only structured buffers are hidden by default |

One shader can support many materials. Editing a material file changes shared values. Editing a timeline effect instance affects one use. Ordinary numbers and 2D vectors support keyframes. Both axes share key times and have separate curves. Playback starts with shader defaults and applies shared values, instance values and frame animation in sequence. Explicit graph inputs and script drawing commands can also pass parameters.

Override individual textures, samplers, gradient stops or curve points per instance. Samplers show the actual inherited mode. Resetting an item clears only local settings. Resetting all parameters preserves animation and drivers. Gradients and curves describe texture values. Timeline keys describe changes over time.

If unmatched material parameters appear after an HLSL edit, rebind old values to compatible parameters or remove them. Names shared across passes require compatible types. Give parameters with different meanings distinct names in source.

### Set material parameters from a C# component

Attach this component and the material from the example above to the same clip or track. In an authorized project, `Evaluate` can set shader parameters directly. A component that only writes parameters needs no `[Output]` or driver.

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("灯光/呼吸")]
public sealed class Pulse
{
    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        var material = inputs.Material;
        material.SetFloat("Intensity", 0.5 + 0.5 * Math.Sin(frame.ClipSeconds * 2));
        material.SetColor("Tone", 0xFF66CCFF);
        material.SetVector("Offset", 2, 0);
    }
}
```

- `inputs.Material` selects `inputs.Materials[0]`. The list follows the host's effect order and includes directly assigned materials and shader graphs. Disabled slots keep their index and ignore writes. Check `inputs.Materials.Length` if the material is optional. Inspect `EffectId`, `Role`, `Enabled` and `MaterialId` to distinguish slots. For a directly attached shader graph, `MaterialId` is the graph ID.
- Use the exact HLSL parameter name. A shader graph accepts its uniform name or the input node GUID as a string. `SetVector` takes a project `Vector2`, `Vector3` or two to four numbers. `SetColor` converts `0xAARRGGBB` to RGBA. Unknown names and incompatible channel counts produce a component error.
- To replace a texture, declare `[Input("art", "Art", ObjectKind = ComponentObjectKind.Texture)] public Guid Art { get; set; }`, bind an image or video, then call `material.SetTexture("Noise", Art)` on a shader that uses that texture. Only assets bound to this component are eligible. `Guid.Empty` clears the slot for the frame.
- The renderer applies writes after animation, drivers and baked values. When components write the same parameter, the last write in evaluation order wins. Skipping the write on a later frame restores the usual value. The changes affect only this instance's render, leaving the shared file, saved overrides and driver results intact.

### Change shaders

A material saves shared settings and references a separate HLSL file or shader graph. In the instance's Shared Shader or the `.nvmat` Shader field, click the filename to locate it in Project or the round button to open the picker. Search by name or path and filter by type when shader graphs exist. The bottom left shows material name and reference count.

In a trusted project select another shader to compare spheres side by side with current shared settings. The parameter list shows reused values, new defaults and unmatched old settings. Change Shader updates all referencing instances. Cancel leaves the file untouched.

Switching retains material ID, instance overrides and animation. Matching internal names, parameter kinds and component counts preserve values. Changing `float gain` to `float2 gain` leaves the scalar unmatched and starts the vector at default. Rebind or remove unmatched settings, or retain them to recover values when switching back. In multi-pass materials only inheriting passes follow the main shader. Shader graphs require no explicit passes.

Component slots and instance parameters use timeline undo and redo. Shader replacement and shared parameter changes use project history and write `.nvmat` immediately. After switching panels use Undo Project Operation or Redo Project Operation under Edit.

### Multiple passes

Select a shader directly for a single filter. For multi-pass blur add horizontal and vertical filters. Automatic input on the second pass reads the first output. Other texture slots may select the original picture or enabled earlier passes. Set resolution scale and enable conditions per step. Adjust downstream manual inputs when disabling upstream steps.

- Empty `Passes` runs the default shader once. Explicit steps run in list order when enabled. Steps without a shader inherit the material shader.
- `Inputs` keys are shader texture names. `-1` means original input. Nonnegative values are zero-based pass indices. The UI numbers steps from 1.
- Expand shader entries and conditions for vertex, pixel or compute entry points. Space-separated material keywords compile to macros with value 1. A conditional pass runs only when its keyword is present.
- Intermediate textures use high precision. See [HLSL](hlsl.md) for compilation, fallback devices and supported data types.

### Graphs and scripts

Inserting a material into a graph creates `LoadMaterial` and `ApplyMaterial`. Connect input picture to the latter. Insert `SetMaterialFloat` or `SetMaterialVector` on the material connection. Branches from one loader can set parameters independently.

C# drawing nodes can create independent instances by project asset ID. This example assumes a frame context `context`, asset IDs `materialId` and `styleId` and a `title`.

```csharp
var material = context.Materials.CreateInstance(materialId);
material.SetFloat("Intensity", 0.75f);
material.SetColor("Tone", 0xFF66CCFF);
material.SetVector("Offset", 2f, 0f);
var command = new DrawCommand(200, 120, 880, 160, 0xFFFFFFFF)
{
    Shape = ShapeKind.Text,
    Content = title,
    TextStyleId = styleId,
    Material = material
};
```

Call `SetGradient`, `SetCurve` and `SetSampler` on the same instance to adjust lookup tables. Here the material already declares the corresponding gradient, curve and sampler.

```csharp
material.SetGradient("Ramp", 0xFF10253C, 0xFF78D7C8, 0xFFFFEBC1);
material.SetCurve("Falloff", new Keyframe(0, 1), new Keyframe(1, 0));
material.SetSampler("RampSampler", "Linear Clamp");
```

Add `command` to the drawing node output. The script worker passes parameters and asset IDs. The frame pipeline draws. Double-clicking source opens the external IDE by default. Change editors in Preferences. See [Solutions, hot reload and compilation diagnostics](script-projects.md).

When retaining versions or queueing export, NanoVideo statically searches from active drawing nodes' `Evaluate` entry for resources used in `CreateInstance`, `new MaterialInstance`, `SetTexture` and `DrawCommand.TextStyleId`. Literal GUIDs, local constants and traceable helper results are included automatically, alongside material shaders, includes, shared textures and project fonts referenced by styles. Analysis executes no user code.

For GUIDs assembled from runtime inputs, table lookups or assets selected from external data, declare each possible resource on a standalone `// @resource` line in the **drawing node script actually used**. Replace these IDs with GUIDs from the material and texture `.meta` files.

```csharp
// @resource 71890c1f-3337-4216-b0f0-ddc7925dbef8
// @resource 475e81b1-83bc-4da7-a219-2ece1ecfe299
```

Use one ID per line. Missing resources or incorrect IDs cause version check errors. Fix references before export. Examples inside strings, ordinary comments and trailing comments do not count. Disconnected drawing nodes and disabled effects add no extra assets.

Copying drawing scripts and textures together in Project updates standalone declarations and GUID literals traceable through asset APIs in the copies. Include helper files containing GUID constants in the selection. Unselected files remain unchanged. For runtime assembly, external configuration and dynamic tables, also check data determining actual values. Right-click a texture and view references to confirm.

## Choose processing space and stacking order

- To rotate deformation with a clip, enable processing before masks and transforms. For glow outside a mask, use a post-transform canvas effect.
- Adjustment layers process the composite below their position. Titles or badges above remain intact. Adjustment masks and opacity limit coverage.
- Default queues assign sibling tracks 100, 200, 300 and so on from bottom up. Moving tracks updates automatic order immediately. Hidden and empty tracks retain slots. Groups and precompositions sort internally.
- Expand render order to fix positions. Larger numbers appear in front. Ties follow original track order. Priority is manual clip value, manual track value, an explicitly designated material queue on the clip, then track order. Adding a material preserves order by default.
- Transitions between clips with different queues follow the track as a whole. Restore Automatic clears the current object's manual value and a clip's designated material source. A manual track value still passes to the clip.
