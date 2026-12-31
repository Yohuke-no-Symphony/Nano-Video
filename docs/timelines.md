# Timelines, clips and reusable effects

English · [简体中文](timelines.zh-CN.md)

Use timelines for shot timing, composition and transitions. Effect graphs define how pictures are generated or processed. A project can have several timelines. Switch by double-clicking files in Project, pressing Enter or using the context menu. The preview tab and timeline title show the current composition.

See [video time and editing](video-time.md) for segmented input, frame rates and sample alignment.

## Start with two shots

1. Create a blank project. Drag images, video, audio, MIDI or `.nvasset` event scores to Project. External files are copied into project `Assets/` and registered. Files already there register in place. This creates no clips. Drag from the file manager directly onto the timeline to import and place clips together.
2. Place two videos end to end on one general track. The same row can hold text, images, sound or precompositions. Normal drops preserve gaps and reject the entire operation on conflicts. Enable Overwrite Editing to trim overlaps. See [Layers and precompositions](motion.md).
3. Drag Built-in Presets → Basic Editing → Cross Dissolve onto the cut, or right-click the join and select a transition. Set Transition Duration to two seconds in Inspector. The 30 presets cover basic editing, motion and geometry, and stylization.
4. Video plays original audio by default. Adjust or detach it in clip properties. Drag narration onto another row. Configure [mixing and visualization sampling separately](tracks.md).
5. For notes or spectrum across shots, create a generator graph under Effect Graphs, wire its [inputs and outputs](visual-programming.md) and drag it to a separate visual track above. Select the instance's audio or MIDI track in Inspector. Extend the effect clip over the music to keep it running through background changes.

### Transition duration

A short dark bar at a cut indicates overlap. Zooming out collapses names to icons or thin lines. Hover over the cut for full name and duration. Drag horizontally to change overlap. Selected transitions have teal outlines and bypassed ones appear gray.

Take two ten-second videos at normal speed. A spans 0–10 seconds and B originally spans 10–20. A two-second transition starts B at 8 for a total of 18 seconds. At second 9 the transition samples A at 9 and B at 1 with 50% progress. Each side receives its own base transforms and attached effects first. Replacing the preset with a [custom transition graph](visual-programming.md) keeps cut duration.

- Only adjacent visual clips without a gap on the same track accept a transition. Its duration cannot exceed either clip or create a three-way overlap. Drag it or edit duration to adjust overlap.
- Ripple editing shifts subsequent clips on that track. With ripple off only the right clip adjusts. Other tracks and timeline markers keep position. Select the transition and press Delete or set duration to 0 to restore end-to-end placement. Bypass keeps the overlap and cuts directly at midpoint.
- Total duration uses the latest end among visible picture and audible audio clips. MIDI, markers and muted stems alone never extend output. With 20 seconds of music and 18 seconds of picture, music continues for two seconds over canvas background if no other layers are visible. Add picture, extend an image clip or adjust the range.

## Overlay a transition timeline

1. Build the overlay on its own timeline. Keep empty areas transparent and enable the checkerboard in Preview to inspect them. The grid is local to the view. An opaque background layer in the source will cover the footage underneath.
2. Optionally add a point marker at the frame that should cover the cut. In the marker Inspector turn on **Use as nesting alignment point**. There is one alignment point per source timeline. Removing the marker or changing its kind clears the assignment.
3. Drag the `.nvtimeline` asset onto an upper standard track. Move the interior guide near the cut, another snap point or the playhead. The closest eligible point wins, with the interior point winning ties. Hold Alt to bypass snapping. Without an alignment point, place and trim the clip as usual. The two shots can remain adjacent.
4. Double-click the instance to edit the shared source. Follow the path back to a parent to recover the instance selection and timeline view. For a change confined to this occurrence, edit **Exposed parameters** in the main content card or add components to the outer clip. Its transform, mask, materials, effects and scripts belong to that instance.

The guide appears at `clip.Start + (marker.Start - child.Range.Start - clip.SourceIn) / clip.Speed`. A trimmed-out marker produces no guide. Changing the source marker does not move previously placed clips. Sound follows the parent mix, including muting, volume and fades. Use a picture-only clip or mute the instance for a silent overlay.

The child is composited with alpha in preview and output. To carry transparency into an intermediate movie, choose MOV with ProRes 4444 or 4444 XQ and enable Alpha. Hide any opaque footage below the overlay if the exported movie itself must contain transparency. See [working with blackboards](motion.md) and [export](export.md).

## Navigate the timeline

The minimap above the ruler doubles as a horizontal scrollbar. Colored bars represent track clips and a yellow line marks playback. Drag the teal rectangle to pan, use side handles to zoom or click outside it to reposition. These actions preserve playhead and selection.

Middle-drag the ruler, marker lane or tracks to pan the timeline. Over tracks you can also drag vertically to browse rows. Middle-dragging the minimap moves the viewport without resizing it. Scrolling over the minimap or Shift-scrolling over tracks also pans horizontally. Cmd/Ctrl-scroll zooms. Show Full Timeline reserves 10% of viewport width on the right. At the far right, the end sits at viewport center, leaving room to place more clips. Blank space alone adds no playback or export duration.

## Tracks, effects and keyframes

| Action | Result |
| --- | --- |
| Click a row header or its left arrow | The header selects for property edits. The arrow only expands or collapses |
| Drag a track header | Reorder hierarchy. Drop in the middle of a group row to nest. Groups can nest and upper visual tracks cover lower ones |
| Click visibility, filter or lock on track header | Toggle visual output, isolate a track or prevent edits. Audio tracks offer mute and solo |
| Drag a clip or edge | Move or trim. Drag a shared boundary without a transition to adjust both sides. Ctrl-drag an edge to change duration and speed. Hold Alt to suspend snapping |
| Drop a processing graph on a visual clip or group | Create an attached effect. Drag block or edges horizontally to set local bounds. Drag vertically to reorder under the same clip or group. Use the row-end eye to bypass or restore |
| Click a parameter's end diamond | Within the active range add or remove a key at the playhead. Double-click a parameter row to add. Drag horizontally for time or vertically for value |

Base transforms run first, followed by attached effects from bottom to top in expanded order. Right-click a clip or group and choose Add Transform Effect to insert a transform between two processing graphs. Groups composite children before transforming and processing the whole. See [Composition order](rendering.md).

Clip keys use clip-local time. Effect parameters use time since effect start. Moving a clip carries attached effects, trimming narrows their active interval and stretching scales curves proportionally. Parameters support hold, linear, smooth and cubic interpolation. Select a cubic key to adjust incoming and outgoing tangents in properties.

### Drag values and edit vectors

Position, scale, anchor and mask offset each use one row with X, Y and a diamond. Position and offset use pixels. Original scale is (1, 1). Anchor and asset focus center at (0.5, 0.5). Focus remains static. Edit canvas width and height, mask width and height, rotation and opacity individually.

Drag a number label or X or Y horizontally for live updates before release. Release commits once. Esc or loss of pointer capture cancels. Alternatively type a value and press Enter. Narrow panels place vector names above inputs.

Both vector components share key times. Dragging a diamond horizontally moves both axes. Select a key and choose All for shared interpolation or X or Y for independent interpolation and tangents. Select a component before dragging vertically. Editing X alone preserves the Y curve.

## Markers and chapters

Right-click the marker lane to choose a type or double-click empty space to add a point. Markers move independently of clips. Range endpoints are draggable. Remove effect bindings before deleting referenced markers.

| Type | Purpose |
| --- | --- |
| Point | One instant. Markers and Ranges activates for one frame interval from the start |
| Range | Start and duration. Read active state, elapsed seconds and progress |
| Chapter | From start to the next chapter or timeline end. Current Chapter and scripts can read it directly |

Export includes named chapters only and excludes chapters at or after the out point. The most recent valid chapter before the in point starts at output zero. Later chapters subtract the in point. Scripts within the range still calculate progress from original chapter starts.

## Make a short portrait cut from a landscape master

1. Right-click the master in Project and choose Duplicate Timeline, or use Picture → Duplicate Current Timeline. Name it Portrait Short. Tracks, clips, effects and markers get fresh IDs and internal references update. Media stays shared. The default independently copies nested compositions, effect graphs and scripts. Choose Link Nested Compositions and Effects to reuse existing designs.
2. Clear timeline selection, click the toolbar gear or choose Picture → Timeline Settings and Range. In Inspector enter width 1080, height 1920, frame rate 30. Dimensions must be positive even integers. Rates also accept `30000/1001`.
3. For a 60-second timeline set in to 20 and out to 30. Enable Restart Animation at Zero and click Apply. An empty out point means timeline end. Full Timeline clears the range.
4. Adjust composition, keys and instance parameters on short-version clips or groups. Double-click the original in Project to check framing, then switch back to export the short.

Clicking the current timeline file also permits direct edits. Selecting another timeline shows its settings first. Choose Open and Edit to switch. Canvas size, rate and range apply together with timeline-specific undo and redo. For one output only, use [export settings](export.md).

New blank timelines in the Timelines directory inherit the current dimensions and rate. Switching files stops playback. Each timeline keeps its own session playhead, viewport and undo history.

### Select animation time

| Mode | First frame seconds and progress above | Use |
| --- | --- | --- |
| Source excerpt | 20 seconds, about 33.3% | Align cameras, particles and gradients with the master |
| Standalone short | 0 seconds, 0% | Restart animation-time opening and subtitle fades |

Both modes sample the same media. Clips, transitions, chapters and MIDI use full timeline positions. Suppose a clip starts at second 18 with a source in point of 1 and speed 1.5×. Two seconds into the short the values are as follows.

| Time node output | [C# frame context](scripting.md) | Value |
| --- | --- | --- |
| Timeline seconds and progress | `frame.TimelineSeconds`, `frame.TimelineProgress` | 2 seconds, 20% |
| Source seconds and progress | `frame.SourceSeconds`, `frame.SourceProgress` | 22 seconds, about 36.7% |
| Clip seconds | `frame.ClipSeconds` | 22 − 18 = 4 seconds |
| Clip source seconds | `frame.ClipSourceSeconds` | 1 + 4 × 1.5 = 7 seconds |

## Reuse graph files

- Each graph drop creates an instance. Editing the file updates all references. Inspector parameter or binding changes affect only one instance. Use Duplicate and Replace for independent nodes. Right-click read-only presets and choose Copy to Project to create editable copies.
- Select nodes in an editable graph and extract them as a graph. Crossing connections become graph inputs and outputs. The selection becomes a node referencing the new file.
- Open the destination graph and drag in a compatible file or right-click it and choose Add to Node Graph. Double-click instances to enter the referenced graph. Use the hierarchy menu to return. Multiple nesting levels work. Cycles raise errors. Scripts can also be reused across graphs. Declare a menu path on a complete class with `[NodeMenu("舞台/光效/光晕")]`. See [Script development](script-projects.md).

## Directories, refresh and handoff

| Location | Contents |
| --- | --- |
| `ProjectName.nvproj` | v1 manifest, asset index, timeline and graph references, active timeline ID |
| `.nvtimeline` | Per-video tracks, groups, clips, effect instances, transitions, curves, markers, range, canvas, rate and backward-compatible encoder defaults |
| `.nvgraph` | Graph reusable on timelines and in other graphs |
| `.cs`, `.hlsl`, `.hlsli` | C# nodes and helpers, HLSL shaders and includes |
| `.nvmat`, `.nvstyle` | Materials and text styles referencing shaders, textures and fonts by ID |
| `.meta` | Stable file or directory ID and type beside its entry |

Put any asset directly in `Assets/` or any subfolder. Keep media and fonts with corresponding timelines, graphs and scripts. Imports from outside the project, including audio, are copied into it. Transfer the whole project directory.

This version reads and writes v1 projects only. For other formats first preserve an independent copy using the corresponding version. The workbench stores snapshots in `backup/snapshot-*.nvproj`. Snapshot media and binary fonts still require original files. Include `Assets/` and `versions/` in backups.

Asset Refresh defaults to automatic in Preferences. Refresh Assets also runs manually with Ctrl+R on Windows or ⌘R on macOS. For external timeline or graph changes with unsaved edits, choose Back Up and Reload to save working edits to project backup before reading disk. Cancel preserves current edits.

Move matching `.meta` files alongside external moves or renames. Missing IDs with multiple candidates may require manual relocation. Prefer workbench moves and renames, especially for media with matching sizes and modification times. Use Duplicate Current Timeline for independent IDs. Direct file copies duplicate IDs.

Back up before editing a timeline or graph concurrently in the workbench and external tools. File conflicts stop saving. Manual refresh can back up current edits before reload.

Pass a registered timeline file directly, preserving its project-relative location. The root should contain exactly one `.nvproj`.

```sh
NanoVideo.Desktop "工程/Assets/竖屏短版.nvtimeline"
NanoVideo.Desktop --export "工程/Assets/竖屏短版.nvtimeline" "竖屏短版.mp4"
```

## Timeline audio views

Click the audio icon on a general track with sound or right-click and choose Audio Display. Collapsed tracks show compact waveforms. First expansion shows waveform above spectrum. Choose waveform only, spectrum only, vertical split or overlay independently on each track. Frequencies rise from bottom to top and brighter cells indicate greater band energy.

- Hover over a general track and Alt-scroll (Option on macOS) to resize only that row. Expanded and collapsed heights persist separately. Groups, effect property rows and empty space ignore this gesture.
- Ctrl/⌘-scroll zooms horizontally around the pointer. At close zoom left and right samples appear and the ruler reaches microsecond precision. At normal 48 kHz speed, 25 ms covers exactly 1200 sample frames. Zoom leaves project frame rate and snapping rules unchanged.
- Views persist locally by project file path, timeline and track. Save As copies the current view, then saves independently. Moving or renaming a project file directly may restore defaults. These view settings stay outside the project and undo history.
