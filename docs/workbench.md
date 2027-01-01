# Workbench

English · [简体中文](workbench.zh-CN.md)

The workbench uses Dock.Avalonia. Main and floating windows share a top title bar design and retain system window buttons. Open Project, Toolbar, Templates and Node Groups, Node Graph, Inspector, Styles, Preview, Source Preview, Timeline, Console and Code Editor from View. Effects panels in older layouts merge into Inspector.

The welcome window groups pinned projects above recent projects. Double-click a project or select it and press Enter to open it. Click the pin to move between groups. Right-click to reveal the folder or remove the entry. The project name determines the initials and background color. Missing projects have gray icons.

The window title shows the timeline, project and NanoVideo in that order. Matching names appear once. An asterisk marks unsaved edits.

Select a clip for base transform, primary content, mask, effects and scripts on one page. Click component titles to expand or collapse independently. Enable switches control evaluation. Clicking a timeline effect expands its instance. To compare a graph node and an instance, pin the instance Inspector before entering the graph.

The object title's “…” menu lists available actions for that object. Copy a built-in preset to the project for editing, open a material graph or add a pass, or detach audio from a video clip with sound. Enter precompositions, make independent copies or restore field defaults here too.

Use the “…” menu on a component's own card for component actions. For example, with two effects on a layer, open the second menu to edit its graph, extend to the end or remove that component. Expand the target card before switching between default and custom forms. Script-defined action buttons remain in the form.

Click Add Component at the bottom to browse categories or search names, or drop a project component script into Inspector. General and group tracks accept compatible filter graphs, materials and scripts. Adding required dependencies and undoing each take one step. See [Inspector API](inspector-api.md) for script fields and custom editors.

Click a file or folder in Project to inspect it. Click a script to preview its source. Double-click to open the editor. Starting a file drag preserves the previous Inspector target. Check the count in the header for multiple selections. The header shows the current name and “…” offers file location and relevant actions. Pin to New Inspector to view several objects. Removing the pinned object temporarily disables the panel. Undo deletion to resume editing. Return from another composition with the locate button. Try instances, variants and independent copies with the [Night Voyage creator guide](creator-workflow.md).

Preview media, fonts, text styles, materials and [source files](inspector-previews.md) at the bottom of Inspector. Click Preview to collapse or expand it. Each pinned Inspector remembers its own choice. Select a font and type in the preview to try it. Multiple material instances share a view of the current composition. Click the link count in the asset header to see referencing files. Errors and warnings appear below the properties.

## Choose text, materials and picture order

Use Up and Down to switch files in Project and Enter to open the selection. To trace a reference from Inspector, right-click an assigned field and choose Locate Object. On a focused section header, Right expands and Left collapses. Layout dimensions share a row and key times with separate curves. Pictures stack by track by default. Expand Render Order at the end of the component list to see actual order, set a value or restore automatic order.

On an empty clip, click the round Source button in primary content. **Built-in** lists Text, Shape and Adjustment layer above eligible project assets. Choose Text to enter the body in Inspector, or Unassigned to clear the content. Search by name or path, use a type filter, or enter a query such as `t:Font`. All types resets the filter within the field’s allowed types. The primary content picker excludes fonts. A single-type picker hides the filter.

Select a text clip and open Styles. Import fonts into Project and assign one to a clip, style or selected characters. Dragging a style to Inspector or the timeline links it. Revert a field or all overrides in the current scope to resume inheritance. Click a material file to adjust shared parameters. Select the clip and use its material card for an instance.

Click an asset name or thumbnail in a reference field to scroll Project to the asset. An amber outline pulses around its row or tile while Inspector keeps the current object. Double-click the same field to open the asset just as you would in Project. A filter that hides the asset clears automatically. Empty fields do nothing.

To replace a reference, use the round button on the right or drop a compatible file from Project. The texture picker searches by name and path and shows thumbnails before confirmation. Cancel preserves the original reference. See the [reference field table](materials-and-styles.md#drag-references-from-project) for compatible media, effects, precompositions and components.

## Music and property drivers

Choose Playback → Music Sources. For manual beats set BPM and first beat. For audio, estimate beats automatically, audition and correct them. Filter MIDI by track, channel, pitch and velocity. Channel controls are disabled for scores without channel data. Adjust beats per asset on multi-asset tracks. Before deleting a source remove references, including bindings from other compositions to instances of this composition.

Expand a property's driver controls to enable, adjust and reorder drivers individually. Drive vector components separately. Manual and current-frame results display independently. Nested instances show computed preview values and may display “—” while waiting for a frame. Convert to Keyframes lets you select a range and sample frequency, edit result keys and restore live calculation at any time.

## Locate problems from Console

The bottom bar shows the latest new issue or log entry, even when Console is closed or filtered. Hover to read the full message. Click to open the corresponding Console tab and select the entry if it matches the current filters. When no entries remain, the bar shows the project name.

In **View → Console**, **Issues** tracks project and source changes, including graph errors. Resolved issues disappear. **History** keeps the latest 10,000 messages from this project session, including rejected edits, asset and IDE sync failures, preview and export messages, and [script output](scripting.md). Filter by errors, warnings and information, restrict to the current timeline, search files, messages or stacks, or collapse duplicates. Clearing logs preserves current issues.

Select a record for details. Available references enable navigation to source, project asset, graph or timeline. Timeline navigation switches to the owner, expands parent groups and selects the clip or instance. Records with frame numbers also move the playhead. Open compilation errors at script or include line and column. See [External editors](script-projects.md). Use Return to Previous View after navigation to restore composition, selection and playhead.

## Task center

Click the list icon to the left of the resolution in the bottom status bar for all windows' project I/O, asset processing, script compilation and sync, template and node group operations, preview analysis and video export. The count includes queued tasks. Starting export opens the panel automatically. Collapsing it leaves export running.

Preferences → General sets maximum concurrent tasks from 1 to 32, default 4. Tasks accessing the same target file run sequentially. Project writes temporarily disable editing in that window from queueing onward. Other windows and the task center remain available.

Task rows show project, timeline or export filename. Preview shows analysis progress while waiting for the first frame. Dual-window spectrum percentages count transformed frames. Normalization and cache saving follow 100%. Stages without countable totals show an indeterminate indicator.

Cancellable tasks show ×. Cancelling import cleans up files copied by that operation. After cancelling preview use the center of the picture to reload. Closing the initiating workbench requests cancellation of its exports and waits for process cleanup. Final file replacement cannot be cancelled.

History retains up to 50 recent items. Clearing history leaves active tasks running. Autosave, backup, edit-triggered preview refresh and draft compilation enter history only on failure.

## Project files and reusable assets

### Dissolve between two images

1. Choose a blank project from File → New Project. Set the canvas size and frame rate.
2. Drag two images from the system file manager to Project, then place them end to end on one visual track. Each image defaults to five seconds. Drag edges to adjust.
3. Expand Built-in Presets → Basic Editing in Project and drop Cross Dissolve on the join. Select it and adjust duration in Inspector. Two five-second images with a two-second transition occupy eight seconds. Audio tracks and chapter markers retain their positions.
4. For a continuous overlay, choose Create → Node Graph → New Generator Graph and drag it to a separate track above the images. Extend the effect across both shots. Moving the transition leaves this layer intact.

### Project panel

Store project assets in `Assets/` or any subdirectory. The toolbar layout button switches between a single tree and two columns. Two-column mode shows folders on the left and current contents on the right. Drag the divider to resize the folder tree. Adjust thumbnails with the top slider or hold Ctrl or ⌘ and scroll over the files. The minimum size switches to a list. Search by combined filenames and types such as `glow t:Shader`, `t:Material`, `t:TextStyle` and `t:Timeline`. The filter button picks types directly. Tree, list and thumbnail views emphasize icons and names and mark problems needing repair. The bottom bar shows the selection path, counts or references. Use the reference button to locate related assets.

Drag the divider beside the timeline track names to resize the header. The welcome window and workbench each remember their own position and size. All projects share the Project view mode, thumbnail size, folder width and timeline header width. NanoVideo stores these values in `window-state.json` alongside user preferences.

External imports including audio are copied into `Assets/`. Files placed directly there register in place to avoid duplication. Same-volume APFS and block-cloning ReFS share data blocks where possible, otherwise files are copied normally. Each copy has a separate file identity. Editing one leaves the other unchanged.

| Location | Common actions |
| --- | --- |
| Empty space and folders | Create folders, timelines, graphs, materials, text styles, HLSL shaders and C# scripts. Import files or entire folders, paste or refresh |
| Timeline | Double-click, press Enter or use the context menu to open. Preview and timeline headers show the current composition. Duplicate a timeline or drop another into the current one as a precomposition |
| Media | Preview, add to timeline or locate and reimport |
| Graph | Drop generators onto visual tracks, filters onto clips or groups and transitions onto joins. Drop graphs into another graph when published ports and nodes are compatible |
| Scripts and shaders | Double-click opens the external IDE by default. Right-click Open With for the built-in editor. Add to Node Graph creates an instance. Removing it preserves source. See [Script development](script-projects.md) |
| Materials and text styles | Double-click to edit. Apply a material or link a style by dropping it on a compatible clip. You can update a style from selected text |
| Project files | Right-click to show references or dependencies, copy paths and open containing folders |

Open **View → Editor windows → Asset dependencies** or use the link button at the bottom of the Project panel. **Show dependencies** and **Show references** in the file and Inspector menus open the same window. It follows a single selection in Project. **Dependencies** lists files the selection uses directly. **Used by** lists files that use it directly. Click a row or select it and press Enter to locate that file in Project. Dock or float the window. Its layout, current file and tab are saved locally for each project.

Ctrl/⌘-click for multiple selections, Shift for ranges or drag a rectangle from empty space. F2 renames. Drag or use Move to Folder to relocate. Ctrl/⌘ with X, C, V or D cuts, copies, pastes or duplicates. Removing a directory can move its contents up one level or trash the entire directory. Resolve references from other assets before deletion.

When copying files together, selected compositions, scripts and media receive new IDs. In Night Voyage, copying and pasting only 雨停以前 keeps the original shared opening. Copying the entire 潮汐来信 folder gives both copied productions a new shared opening while their titles and animations remain independent. Asset-specific beat adjustments follow copied audio. Copying and pasting a variant saves the current design as an independent composition. Right-click Duplicate Timeline to choose whether to link nested compositions and effects. Use Create Variant or Save As for the whole project to continue receiving source updates.

Select a texture and use View References to find drawing scripts using it, then navigate to graphs. Recognized script references block isolated texture deletion or import undo even for nodes temporarily disconnected from picture output. For runtime texture selection, [declare possible assets](materials-and-styles.md#graphs-and-scripts).

Canvas, timeline and instance parameter undo affects the owning composition only. Project and shared assets use project history, available directly under Edit → Undo Project Operation. Text fields take priority for shortcuts while editing. For example, after changing a title and dragging external video into the picture, undo twice in Timeline to remove the clip and restore the title. The imported video remains in Project.

Moves, renames, matching `.meta` and HLSL references can be restored together. Explicit import undo moves only unmodified, unreferenced copies created by that import. Originals stay. Reverted copies go to project `backup/undo-*` and support redo in this session. Backups left there can be recovered manually after closing. Resolve reference conflicts, occupied paths or external file changes before retrying. Restore trashed assets through the system together with matching `.meta` files.

Dragging external files to Project copies and registers them without creating clips. Tracks, sampling bindings and range stay unchanged. Drag directly from the system onto the timeline to import and place together. Reuse library assets repeatedly with independent clip trims, positions and effects. Audio, video, images and MIDI are copied into the project. Files already under `Assets/` register in place.

To share across projects, select files or folders in Project and use File → Export Asset Package to save a `.nvpackage`. In the destination project use File → Import Asset Package and review dependencies and matching GUIDs. See [Asset packages](asset-packages.md) for update, skip, independent copies and preserving variant relationships.

Built-in Presets shows a lock. All 30 transitions in three groups are ready to use. To customize, right-click and choose Copy to Project or select a cut's transition and choose Duplicate and Replace in Inspector for an independent copy at that cut.

Filter Templates and Node Groups by built-in or personal origin. Double-click a compatible template to copy its active timeline and dependencies into a new timeline. With an editable graph open, double-click a [node group](../node-groups/README.md) to insert it. For whole-project templates use File → New Project. See [Asset reuse](library.md) and [Multiple timelines and subgraphs](timelines.md).

## Select part of a source

Click to select in Project. Double-click video, audio, images or MIDI to open Source Preview. Source and program have separate playheads. On first open, wide center areas show both side by side. Narrow windows use tabs. You can also float the panel. Sources open paused. With source focus, Space toggles playback and arrows step frames. Video steps by source timestamp and audio by one sample frame. Playing one panel pauses the other.

Move the source playhead and press I and O for inclusive in and exclusive out. Drag markers at the ends of the strip below to refine or use range playback to audition. Audio and video with sound offer waveform and spectrum switching and wheel zoom on the waveform. Images offer transparency grid, fit and actual pixels. MIDI piano roll shows beat position, pitch and velocity. Middle-drag to pan a zoomed program or source picture, waveform, spectrum or piano roll. The playhead and range selection stay in place.

Use + to save the range as a named subclip. Click the source name to return to the full source or another range. Rename, copy or remove selected named ranges. Right-click the asset in Project to choose a named subclip. Subclips record original asset ID, range and audio/video selection only. Last browsing position, unsaved in and out points, zoom and spectrum switch persist locally per project and asset.

Drag the original file from Project for full content. Drag from the source picture, drag handle or audio/video buttons for the range, optionally picture-only or sound-only. Placed clips retain original trim handles. Renaming or deleting the subclip leaves edits unaffected. At the program playhead you also have these actions.

| Action | Effect on existing clips |
| --- | --- |
| New layer | Play on a new track and leave underlying clips in place |
| Insert | Select a target track first. Split at an internal insertion point and push right-hand content later. Other tracks participating in synchronized insertion move too |
| Overwrite | Replace only the selected duration on the target track. Positions outside stay unchanged |

Unsynchronized music, subtitles and MIDI remain in place during insertion, as do chapters and global markers. When splitting a referenced clip, synchronized titles, effects and components shifted later continue sampling animation on the right side. Locked tracks or transitions that cannot split safely cancel the whole edit. Undo once to restore placement.

Overwriting, trimming or removing clips may also remove an effect or transition. If other properties or components still read that object, the timeline stays intact. Change the driver source or remove the binding before retrying.

### Toolbar and Preview controls

In the Studio layout, Toolbar sits below Project on the left. Select Add text or Add shape to insert a layer at the playhead on the current timeline. Float, dock or hide Toolbar independently. Choose **View → Toolbar** to open it in an existing layout.

Below Preview, the frame controls, play button and timecode are on the left. Monitoring and zoom controls are on the right. Click the speaker to mute or unmute. While muted, drag the slider to set the level for when you unmute. New windows use the last volume setting. Mute applies only to the current window. Monitoring leaves system volume, Source Preview, track mixing and exports unchanged.

The Preview title bar shows the canvas size and includes toggles for simplified preview and the transparency grid. Select Preview Quality in the title bar to change the preview resolution. Initial quality is full. All local project windows share the last choice across restarts. Full, 1/2 and 1/4 fix quality for playback and scrubbing. At 1/2 a 1920 × 1080 picture processes at 960 × 540. Only selecting Automatic adapts quality to load. Complex pictures at fixed full quality may drop frames. Hover for actual dimensions.

Click **fps** in the same title bar to adjust preview rate during playback. Follow Timeline is default. Caps include 15, 24, 25, 30, 50 and 60 fps. Rate and quality persist independently across windows and restarts. With 30 fps selected on a 60 fps timeline, the title bar shows “30 / 60 fps” when space permits and full quality retains original dimensions. Actual speed depends on hardware and workload. Timelines below the cap play at their own rate.

Rate limiting only changes picture selection during program playback. Music, timeline speed, keys, source monitor and export remain unchanged. Pause, ruler scrubbing and stepping can reach every original frame. Materials and particles with history still need intermediate states, so 30 fps may require more than half the computation of 60 fps.

Pause and stepping restore original precision. Resume uses the selected setting. Effects unsafe to scale always use original precision. Source Preview follows playback quality when fitting the window and reads original frames at explicit zoom. Source strips and waveforms seek using original presentation timestamps. Proxy frames are reused only in memory and released on source closure. Preview quality never changes canvas size or export files.

## Graphs and numeric editing

Open an effect graph or subgraph in Project, then use Add Node or right-click empty canvas to open the library. Browse levels or search keywords. F centers all nodes. Middle-drag to pan the canvas. Space toggles playback. Text and code editors reserve Space for typing. Preferences controls shortcuts, language and external editor.

Clicking a Shader Graph or VFX Graph file shows the whole graph in Inspector. Select a node for local parameters and clear selection to return to the file. Pin the file Inspector to compare nodes in another graph. Graph edits affect referencing instances. For one clip select it on the timeline.

- **Shader Graph** lists vertex, pixel and compute outputs. Follow connections to neighboring nodes. Layer input textures come from composition context. For a project texture, select the texture node, choose “…” → Convert to Texture Property in the header, then set a reference. Parent graphs supply shader subgraph texture connections.
- **VFX Graph** groups public inputs, emission, initialization, simulation and output parameters. Connected ports show input sources. Textures and collision masks use still images. Regular material texture slots also accept video. Copy built-in presets to the project before editing.

| Category | Common paths |
| --- | --- |
| Input and Analysis | Assets → Audio Input, MIDI Input, Image input. Analysis → Spectrum Analysis, Volume Envelope |
| Time and Numbers | Time, Number, Math → Multiply, Range Mapping → Cubic Smooth |
| Logic and Flow | Compare, Conditional → Layer Branch, Loop → Loop Input and For Loop |
| Variables | Write Variable, Read Variable |
| Graphics and Effects | Spectrum, Notes, Chapter Stage, Particles, Dynamic Background |
| Layers and Output | Layer Transform, Alpha Mask, Layer Composite, Picture Output |
| Scripts | C# Compute, C# Drawing, HLSL Shader |

Drag right outputs onto matching left inputs. Reconnecting replaces an old wire. Right-click inputs to disconnect. Click unconnected numbers to edit inline. Enter confirms, Esc cancels and clearing restores defaults. Connected fields use upstream values. Switch operations on cards. Pair variables and loops by names atop cards. Practice frame-based movement, branching and loop copies in [three wiring examples](visual-programming.md).

## Node colors

Click the swatch left of a color field in properties. Adjust hue and saturation with the wheel and brightness with the right slider. For primary colors supporting alpha, drag opacity or enter RGBA channels from 0 to 255. Eight-digit primary colors use `#AARRGGBB`. Six-digit `#RRGGBB` is opaque. Dynamic Background's secondary color uses RGB.

Compare old and new colors and confirm. Back in properties choose Apply Properties to write the project. Cancelling the picker preserves previous input.

## Common menus

| Entry | Purpose |
| --- | --- |
| File | Welcome and recent projects, new, open, save, save as, restore from backup, [import and export asset packages](asset-packages.md) and export video |
| Edit | Undo, redo, project settings and preferences |
| Assets | Import media, refresh assets (Ctrl+R on Windows, ⌘R on macOS) |
| Playback | Play/pause and return to start |
| Picture | Create or duplicate timelines and adjust canvas, rate and range. Select a clip to edit shot transforms in properties |
| Code | Edit selected nodes, [open script project in IDE](script-projects.md), import or export individual scripts. After reviewing external source allow this run or stop and revoke authorization. See [C# nodes](scripting.md) and [HLSL](hlsl.md) |
| Help → About | Show NanoVideo version, copyright and license details. Also available on the welcome page's left |

## Project settings and preferences

- Edit → Project Settings changes project display name and [default namespace for new C# scripts](script-projects.md). Applied changes support undo and redo. Saving writes `.nvproj`. Changing the display name preserves filename and directory.
- Clear timeline selection or choose Picture → Timeline Settings and Range to edit width, height, rate and range in Inspector. Enter rates such as `60` or `30000/1001`. Click another timeline in Project to inspect its settings. Choose Open and Edit to change them. Timelines save independent settings and undo history.
- Edit → Preferences manages local language, shortcuts, external editor, autosave and asset refresh across projects.
- Shortcuts group by menu. Search action names, groups or keys. Select an action to see its binding below. Click Record Shortcut and press the new combination, or Esc to cancel recording. Apply saves changes.

### Preview and export codec settings

Choose preview decoding, quality, frame rate and GPU texture cache under Preferences → Rendering Pipeline. Quality and rate synchronize with the Preview title bar. Applied settings persist locally across project windows and restarts.

GPU texture cache defaults to Automatic. Metal adapts to canvas size and available memory. Other backends keep existing defaults. Custom sets a per-context limit in MiB effective on the next draw after applying. Enter 1 through the local maximum shown, based on runtime-reported capacity which may differ from current free memory.

Full-quality compositing and windows may each have a context allocating on demand. Video decoding, active frames, shaders and other applications also consume memory. Small caches may require repeated uploads. Increasing a cache already holding its working set may yield no speedup. Returning to Automatic clears the manual cap.

File → Export Video selects export decoder, encoder, container and audio mode. Scale proportionally or specify output dimensions, rate and range individually. Choose ProRes 4444 or 4444 XQ and enable RGB + Alpha for transparency. These options affect one job only.

Preview decoding, export decoding and hardware-capable encoders offer Automatic, CPU and GPU. Automatic selects decoders per asset and the encoder independently. Forced GPU reports unsupported assets or devices. Inspect actual backends in preview and export. See [Media sampling](media.md) and [Export settings](export.md).

## Docking and layouts

Drag panel headers or tabs to dock and group. Drag splitters to resize. Recover closed panels from View or use Float Panel for a separate window. Dock to Main Window restores the original group. If collapsed, it uses the graph group or first available group.

Layout offers creation, programming and preview presets. Save Layout As records current splits and floating windows. Personal layouts support apply, update, rename and delete. Normal closure saves sessions under `NanoVideo/Layouts/` in local application data. Main windows use available indices in separate `session-N.json` files and share personal layouts in `layouts.json`. Restore adjusts floating positions to current monitor work areas and scaling.

## Integration and tests

The desktop composition entry uses `MainWindow.SetPanel` for docked panels and `AddMenuCommand` for commands and shortcuts. Layout changes reuse controls and contexts. Theme resources live in `src/NanoVideo.Desktop/Workbench/WorkbenchTheme.axaml`.

Run `dotnet test tests/NanoVideo.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~WorkbenchLayoutTests` for shortcuts, floating, redocking, hiding, retained controls, personal layouts and cross-display correction. Verify real multi-monitor dragging and native window buttons on each system separately.
