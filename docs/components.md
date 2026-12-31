# Clip components, graphs and render sessions

English · [简体中文](components.zh-CN.md)

For layered artwork and reusable motion, see [Animate a layered 2D character](rig-animation.md).

## Animate a title with particles

1. Create text in the timeline. Select the clip and key its base transform position twice to set a path for the whole title.
2. In **Add component**, add whole-layer motion and per-character animation. Set the former's amplitude to `(0, -12)` and frequency to `0.5`. Give the latter an amplitude of `(0, -6)` and stagger of `0.08`. The whole layer now floats along its path while clusters rise in sequence. Disable either component to see the original curves remain unchanged.
3. Drag the built-in snow graph onto the title. Select the new particle effect and edit its instance emission rate. Drop the same graph on an empty track for an independent particle layer. Both instances share a definition and keep their own overrides.
4. Alternatively, add the particle component first. An empty slot preserves the component and skips rendering. Drop a graph file into the typed slot, choose an existing graph or create one. To edit a built-in graph's nodes, copy and paste it into a project folder and assign the copy. Ordinary file reference rules leave other instances on the original.
5. Assign a `.nvmat` in the content material slot to shade just the text. To tint the whole result, add a material effect at the canvas stage. Use the Inspector for local changes. Editing the shared material affects every inheriting instance.
6. Drop a transition on the left edge, right edge or cut between clips for an entrance, exit or two-picture transition. Change duration on the timeline. A single-sided transition uses transparency for its other side, or the original picture below an adjustment layer. A two-picture transition belongs to the cut. The videos sample independently and audio follows the timeline mix.

## Choose a component

| Need | Component | Rules |
| --- | --- | --- |
| Position, anchor, scale, rotation and opacity | `ClipTransform` | Exactly one, created with the clip and permanent |
| Primary content | `ContentComponent` | Text, video, image, shape, standalone audio, MIDI, generator, precomposition and adjustment layer share a single slot, even when disabled |
| Additional motion | `PositionMotion`, `TextMotion` | Multiple allowed. Text motion uses laid-out text clusters, transforming fill, stroke and shadow together |
| Shade content | `ContentMaterial` | At most one for text, image, video, shape, precomposition or generator |
| Local mask | `LayerMask` | At most one. Supports rectangles, ellipses, Bézier paths, inversion and feathering |
| Reorderable processing | `Graph`, `MaterialEffect`, `ShaderGraph`, `VisualEffect` | Stack order within each stage. Switch between local and canvas space |
| Output properties | `PropertyGraph`, `ScriptMachine`, C# components | Bind by instance ID and output field. Set the target explicitly. Existing keys can remain |
| Single-sided transition | `Entrance`, `Exit` | One per edge, automatically aligned |
| Two-sided transition | `Transition` | Own effect instance bound to a cut and left/right clip IDs on the same track |

The primary component determines clip kind. A `ClipKind.Empty` clip has no primary content. You can select and edit a transform-only clip without extending the automatic output range. An enabled `VisualEffect` with a graph can generate independent output. Video and precomposition can both contribute sound and picture.

### Reorder components

Click card titles to expand or collapse and use the left checkbox to enable or disable. Disabling a mask preserves its shape, path and keys for reactivation. To delete it, choose **Remove component** from **…** on the right.

The base transform stays first. Drag other card titles up or down, or use **Move up** and **Move down** in **…**. Timeline effect rows mirror the Inspector. You can drag their headers too.

- Effects in one stage run bottom to top. For blur followed by grading, place grading above blur in both panels.
- Scripts execute top to bottom in Inspector order. Moving across stages only changes display order. Use the processing position inside the material component to switch between before and after the transform.
- Enabling, removal and sorting support undo and redo. Collapsing a card affects only this view.

### Replace, copy and split content

- Replace preserves clip ID, range, common curves and compatible components. Replacing text with video keeps whole-layer motion. Text animation reports a missing dependency and keeps its parameters and curves. Rebind manually after switching back. One undo restores the whole replacement.
- Shorter video keeps the clip duration. Beyond the end, the last frame holds and audio falls silent. You can keep original sound in a separate clip when replacing video.
- Incompatible exposed precomposition fields and customized generator settings stay suspended. Restore them on a compatible target or explicitly discard. Matching names alone do not establish references.
- Normal copies allocate new local IDs and remap internal references. Instances can still share graphs, materials and assets. Trimming and splitting preserve source sampling time and simulation offsets. Clearing a graph slot bypasses it. Missing files keep their references for repair.

## Five graph modes

One editor adapts its blackboard, search, port validation, wiring, extraction, undo and MCP operations to the current graph. Filters, generators and transitions share the picture evaluator.

| Mode | Stored `GraphKind` | Inputs and outputs |
| --- | --- | --- |
| Property | `Property` | Time, chapters, beats, numeric and vector operations. Bind each output to a compatible property |
| Picture | `Generator`, `Filter`, `Transition` | Generate, process or blend A/B pictures into a single `Layer` output |
| Shader | `Shader` | Nodes filtered by vertex, pixel or compute stage. Meshes, textures, structured buffers, history and custom HLSL functions |
| Particle | `Vfx` | Source → emission → initialization → motion, collision and trails → drawing → picture output |
| Visual script | `Script` | Clip entry, beats, markers, conditions, loops, property selection and emission counts. Drivers connect outputs to components |

Nested graphs need public outputs, compatible port types and nodes that the parent can evaluate. Shader function outputs and rendering stages can coexist. Existing `Subgraph` and `ShaderSubgraph` files can still be opened and referenced. Inputs and outputs use node IDs, so renaming and reordering preserve references. Inspect references before deleting or changing a used port. Choose a compatible type for rebinding. Graphs hold defaults. Instances hold parameters, curves, drivers and baked results.

Property, picture and visual script graphs support `Number`, `Vector2`, `Vector3` and `Vector4`. Color uses RGBA. Connect individual channels with split and combine nodes. Two- and three-axis keys share time. Select timeline keys to adjust X, Y and Z interpolation or tangents separately. Four-channel values use regular vector or color controls. Shader graphs also support textures and buffers. See [HLSL](hlsl.md) for reflection and material properties.

Layout size is a pixel pair for images, video, text, shapes and nested compositions. Drag width or height separately. Key both at one time using the diamond or link a two-axis property graph or visual script output. Clips without an explicit box start at project size. Each dimension is at least one pixel. Resizing keeps the fit mode, canvas and transform in 2D.

### Trigger stardust with markers

1. In a visual script connect `OnMarker.value` to `Emit.trigger`. Set the count per event, connect `Emit.value` to a numeric graph output and optionally choose a marker source.
2. Expose a numeric particle graph input and connect it to `VfxEmit.events`. Set continuous rate and initial count to 0 and `perEvent` to 1.
3. Attach both graph components to one clip. Add a replacement driver on the particle instance's numeric input and choose the script component and output. Passing a marker triggers emission. Alternatively use `VfxMarker`, `VfxBeat` or `VfxNote` directly.
4. Visual scripts evaluate at the requested time. `SetProperty` selects a triggered or fallback value. `Emit` provides a count. Drivers bind the target. Revisiting a frame neither appends commands nor consumes events again.

### Edit emission, fields and collisions

Choose point, rectangle, circle, text outline or image mask. Content-based sources can use a picture input or the clip's text or image. Empty clips require input for these sources. Initialization controls lifetime, speed, size and variation. Emission controls capacity, seed and rate.

Feed `VfxParticle` position, velocity or age into numeric operations. Send two-axis acceleration to `VfxField` and wire it to `VfxMotion.force`. Only that branch evaluates per particle. Add gravity, wind, drag and noise as needed. `VfxCollision` tests paths against canvas bounds and masks, with configurable restitution or removal on contact. Drawing supports start/end color, size, glow, textures, materials and trails.

CPU simulation advances at a fixed 120 Hz. Full steps persist. A partial final step affects only the current frame. Counts include events in the actual interval. Drawing can use GPU instancing with Skia fallback. Snow, fireflies and stardust use regular graph nodes.

## Lifecycle and developer entry points

| Stage | Main interfaces | Invariants |
| --- | --- | --- |
| Attach and validate | `IComponentHost`, `ClipComponentStack`, `ComponentCatalog`, `ComponentLifecycle` | `OnAttach` checks eligibility and sets an initial range. `OnValidate` checks exclusivity, dependencies, ranges and duplicate IDs. `OnDetach` checks active references |
| Edit | `ClipComponents`, `ComponentEdits`, `ScriptComponentRules` | Inspector, drops and MCP share timeline changes and track locks. Projects store declarations, asset references and instance values |
| Prepare | `FramePipeline.LoadAsync`, `IComponentPreparation` | Check trust, dependencies and compilation first. Prepare assets, programs, script resources and subcompositions on demand |
| Evaluate | `IFrameSession`, `IPreviewSession`, `IExportSession` | Shared frame requests. Preview alone accepts interactive quality. Export adds audio and parallelism |
| Restore | `IComponentState<T>`, `ComponentHistory<TKey,TState>`, `IStatefulComponent` | Isolate by session, instance, nested path and version. Seek back to a valid earlier snapshot, then advance. If invalid or absent, replay from the effective start |
| Release | `FrameSessionLifetime`, `FrameLease`, `Dispose` | Cancel work on close. Release after the last user exits. Draw delegates from closed sessions stop submitting |

Snapshots are runtime caches. GPU history textures and buffers restore on the same device and process. Independent exports rebuild history from the frozen version. C# uses versioned byte snapshots across workers. See [script projects](script-projects.md). Opening a project or inspecting static declarations never runs untrusted scripts.

## Exact and simplified preview

Preview starts at full precision. Simplified preview defaults off and is independent of resolution. It reduces particle glow and trail drawing during scrubbing and playback while keeping simulation steps unchanged. Stopping interaction requests an exact frame. Stateful shaders isolate history caches by preview mode. Final video, requested PNG frames and MCP exports use exact evaluation.

See [compositing order](rendering.md), [validation](validation/clip-components.md) and [MCP operations](mcp-tools.md).
