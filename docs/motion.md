# Build a reusable program card with layers

English · [简体中文](motion.zh-CN.md)

## Arrange media on the timeline

A standard track is both an editing row and a layer in compositing order. Text, shapes, images, video, audio, MIDI, effects and precompositions share that row. Put simultaneous pictures on separate rows. Higher pictures cover lower ones. Use track groups for hierarchy and shared transforms.

Leave gaps freely. Dragging does not snap, ripple later clips or switch rows automatically. Clips may touch edge to edge. Overlapping normal clips cancels the whole operation. In overwrite mode, material outside the overwritten interval keeps source timing and keys. For overlap on one track, add a transition between adjacent shots. Remove it before cutting or overwriting part of it.

Video plays with its sound. Detaching creates a standard track below in the same group and disables the video's sound. See [mixing and sampling](tracks.md) for video, voiceover and audio-driven effects.

## Seek, select and move keys

Click or drag on the ruler with time labels to move the playhead. Marker rows, waveforms, tracks and property rows preserve playback position. The overview only changes the visible area. For example, pause at second 10, click a blank spot at second 20 and press `M`. The marker still lands at second 10.

Click an empty part of a standard track to clear the selection and make it the paste target. Keyboard paste starts at the playhead. **Paste here** in the context menu starts at the pointer. Drag from gaps or below the last track to marquee-select clips across tracks. Hold Ctrl, Command or Shift to adjust the selection.

On expanded property rows, start a marquee in an empty area to select keys across rows. Drag any selected key to move the group with relative timeline times intact. Paste back to the original channels with the earliest key at the paste position. Delete removes only selected keys. Position and scale axes share key times and have separate tangents. Esc or losing pointer capture cancels a drag. Locks, bounds and collisions with unselected keys leave the entire group in place.

## Create a card

1. Start with a blank timeline. Add text or a shape from the toolbar or by right-clicking an empty area of the target track. Double-click text on the canvas to edit. Enter accepts, Shift + Enter starts a new line and Esc cancels.
2. Drag icons and portraits to different rows. Fit to visible content for images with extensive transparent margins. Bounds, pivot and rendering use that fit. Use full-image fit to keep the margins.
3. Draw the background with shapes. Enable gradient fill to choose a radial gradient. Edit Bézier vertices and handles. Animate stroke progress from 0 to 1 to draw a line. Invert, feather or move a mask.
4. Expand keyframe channels to set times and values for position, scale, opacity, text reveal, stroke progress and mask parameters. Clips use local time. Groups use timeline time. Text animation respects grapheme clusters.
5. Give replaceable text and image clips an exposed field name. In the main timeline drag the layout timeline from **Project** into position. Select the precomposition and fill in this program's content in Properties. Internal field IDs preserve values across display name changes.

## Reuse, copy and link

- Insert the same composition with independent outer timing, placement and field values. Editing the internal layout affects all instances referencing it.
- Normal copy and paste creates independent nested compositions, effect graphs, subgraphs, curves and scripts. Source media stays shared. **Linked paste** keeps the design in sync.
- **Manage links** lets you link style, animation and effects separately. Unlinking preserves the current look. Choose an independent copy of a precomposition to edit its internal design separately.
- Compositions cannot contain themselves directly or indirectly. Main timeline export samples children with the outer clip's source in point and speed. Transparent areas reveal layers below.

## Share values with a timeline blackboard

Select the timeline and expand **Blackboard** under the canvas settings. Pin this Inspector to keep the list visible while working with a selected clip in another Inspector. Use **+** to add an entry, drag its handle to reorder it, set its default and use the eye to choose whether parent instances can see it. Use the entry menu to locate references. Names are unique within a timeline. Renaming preserves bindings by ID.

For example, create a color from the fill row of a ribbon and bind a second ribbon to the same entry. Use the variable menu on a compatible row, or drag the entry from a pinned Inspector. The variable supplies the whole value. The original manual value, keys, drivers and bakes stay in the source. Unbinding reactivates them. Release dependent bindings and instance edits before deleting an entry or changing its type.

Pasting clips into another timeline copies the controls they use. If a name is taken, the copy gets a numeric suffix. Extracting bound clips into a composition creates public inputs linked to the original variables.

Each instance starts from the child defaults. Override an input, reset its value to inherit again, or bind it to a variable on the parent. Publish the parent variable to pass it up another level. Scalar, two-axis and three-axis numeric inputs accept keyframes on the parent clip's clock and numeric drivers. Four-channel numeric inputs support drivers. Inputs used only for volume accept constants and keyframes, matching the sample mixer. Colors retain alpha. Other choices include text, switches, enumerations, media and project fonts. Enum choices and asset types must match their targets.

Resetting the whole input group also removes its keys, drivers, bakes and parent bindings. Replacing the source temporarily suspends the old inputs. Putting the original source back restores them unless you discarded them. [MCP](mcp-tools.md) and [C# editor tools](inspector-api.md) use the same declarations.

## Save processing steps as an effect

**Extract from a layer.** Right-click a visual clip and select **Extract as effect**. For the starlight layer in the programming edition of Night Voyage, keep the component, opacity driver, star trail filter and starlight material. Manual keys stay on the layer unless you select properties to move. Preview and save with **Link original layer**. A new `.nvgraph` and one instance replace the selected steps. Media, trimming, masks, position and other unselected items stay. Choose **Save effect only** to keep the original processing steps too.

**Build from scratch.** Choose **New reusable effect** from the Project graph menu or node editor toolbar. Begin with a layer passed straight through. Add music drivers, compiled components, filters and materials. Try a test layer or project image and adjust public parameters and preview time. You can keep wiring in the node editor after saving. The test picture stays out of the dependency list. Project trust still applies to component and material scripts.

Drag the effect onto a visual clip. Confirm required sources when placing it. One music input and one music controller match automatically. Edit parameters, keys and drivers in the instance's Inspector card. Limit processing to part of a clip with instance start and duration. In the node editor, list graph instances to see timelines, tracks and clips, including uses through parent graphs.

- Unmodified instances inherit new numeric or vector blackboard defaults. Renaming or reordering inputs preserves settings. Before deleting or changing the type of an input in use, rebind to a port of the same type.
- **Input options** can restore a default, unlink a driver or remove animation separately. A full reset clears the value, driver, keys and baked ranges. Right-click a media input to use its graph default or disconnect the source. A disconnected input stays empty even when the graph has a default asset.
- Extract only contiguous filter steps at the same transform stage. Reusable effects cannot themselves be packed as inner filters. Direct readers of selected steps prevent linking. Use **Save effect only** to retain the original layer.
- With unsaved changes, effects and links stay in memory until project save. If a second timeline uses the effect, undo that placement before undoing creation.

## Drive an effect with data

Choose an input on the effect instance. Track bindings follow active clips in a row, clip bindings follow selected content and asset bindings read the file at timeline time. A split retains both halves in an existing binding. You can narrow it to one. Normal copies do not join existing inputs automatically.

| Simultaneous inputs | Result |
| --- | --- |
| Audio | Mix raw signals before waveform or spectrum analysis |
| MIDI | Merge events by time |
| Images and masks | Composite in layer order |
| Position, anchor and other layer properties | Use the upper active clip |

Preview cuts on the main timeline and choose **File → Export video** for MP4. A project with no audible parts produces a video-only file. See [export](export.md) for project and command-line workflows.
