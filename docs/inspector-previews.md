# Inspector previews

English · [简体中文](inspector-previews.zh-CN.md)

## Select and play an asset

Select a file in Project and expand the preview at the bottom of the Inspector. Dynamic previews share play, pause, seek and a time display. Pin an Inspector to compare two independent sessions. Collapsing, hiding or switching away stops that preview.

Drag the divider above the preview to resize it. Double-click to restore the default. Each Inspector keeps its height across selections and while collapsed. The gear in the preview header lets you choose a referencing timeline, change sample images and adjust inputs for this preview only.

| Asset | Preview |
| --- | --- |
| Video, audio, MIDI | Watch the video, waveform or note view. MIDI shows notes and position without synthesizing instruments. |
| Images, fonts, text styles, materials | Inspect the picture, typesetting or material sample. Material rendering respects project trust. |
| C#, HLSL and HLSL includes | Read the source with line numbers. Errors and warnings appear below the properties with line and column details when available. |
| JSON, XML, Markdown, TXT, CSV, TSV and YAML | Read the beginning of the file. A message indicates when the preview is truncated. |
| Rigs, controllers, masks | See the bind pose, play animation layers or inspect weights. Missing artwork falls back to bones. |
| Actions and poses | Choose or drop a project `.nvrig`. Double-click the motion to keep that rig in the [animation editor](rig-animation.md). Zero-duration poses show a still frame. |
| Timelines | Play the selected range at its own frame rate with its own mix. The active workspace timeline stays unchanged. |
| Generators, filters, transitions, shaders, VFX | Temporary clips use the production rendering pipeline. Select sample images for filters and transitions. The two transition inputs overlap from second 2 to 3. Seeking VFX samples the simulation at the requested time. |
| Property graphs, script graphs, subgraphs | Adjust inputs and inspect supported outputs. For context-dependent graphs, select a timeline using the graph to see it in the composition. |

The preview rig is remembered locally per project and motion GUID. Matching uses IDs of the same type first, then unique names. The warning lists unmatched channels. Unmatched targets keep their bind values. Only handles with an unambiguous source channel can write keys. Auditioning changes neither file. Reset to return to the original rig.

## Native extensions

Call `registry.RegisterPreview("Timeline", context => new MyTimelinePreview(context))` inside `IDesktopExtension.Register`. Return a new Avalonia control for each Inspector. `DesktopPreviewContext.Asset` describes the selection. Use `await context.AssetDatabase` to read the snapshot. Bind `InspectorPlaybackBar.DataContext` to a local `IInspectorPlayback` session to share transport controls. Release rendering and audio resources on hide or detach. Native registrations take precedence over script previews, followed by the built-in view.

## Draw a preview from a project script

Copy [Pulse.cs](../examples/InspectorPreviews/Assets/Pulse.cs) into `Assets/` and [PulsePreview.cs](../examples/InspectorPreviews/Assets/Editor/PulsePreview.cs) into `Assets/Editor/`. Trust the project only after reviewing its code. Create **Examples / Pulse**, select the new `.nvasset` and expand the preview at the bottom of the Inspector. Press Play, drag with the left button to seek or roll the wheel to step through frames. With the canvas focused, press Space to resume. Set **Duration** to zero to try a static preview.

The host reserves middle-button dragging for panning. Use **−** and **+** to zoom. Press **Home** or click **Fit** to reset the view. Scripts receive wheel events and pointer coordinates mapped back to the drawing canvas, even after panning or zooming.

Add `IInspectorPreview` to the type marked with `[CustomEditor(typeof(Pulse))]` and implement `void Draw(InspectorPreviewContext preview)`. A single registration can also implement `IInspectorEditor` for the [Inspector form](inspector-api.md). A preview-only editor keeps the standard fields. Each visible preview gets its own instance and worker, separate from the form and from pinned copies.

| Member | Purpose |
| --- | --- |
| `preview.AssetId`, `preview.Load<T>()` | Read the selected asset. The example uses `Load<Pulse>()`. Other targets include `TextAsset`, `MaterialAsset` and `RigAnimation`. |
| `preview.AssetDatabase` | Read related assets by GUID through the current snapshot. Use `Canvas.Image` with an image GUID. |
| `preview.Canvas` | Draw lines, rectangles, outlines, ellipses, text and images. X spans 0–1000. Y, font sizes and strokes use logical pixels. Use ARGB colors or workbench theme resources. |
| `preview.Width`, `preview.Height`, `preview.Zoom` | Read the viewport size in logical pixels and the host zoom factor. The canvas keeps its 1000-unit width. |
| `preview.Canvas.Event` | Read `Kind`, `Button` (such as `Left` or `Right`), `X`, `Y`, `Delta`, `Key`, `Modifiers` and the dropped `AssetId`. Events include `down`, `move`, `drag`, `up`, `cancel`, `wheel`, `key`, `drop`, `focus` and `blur`. An empty kind requests a redraw. |
| `preview.FrameRate` | Read the project frame rate. One frame lasts `(double)rate.Denominator / rate.Numerator` seconds. |
| `preview.Duration` | Set this on each draw, in seconds. A positive value shows the shared playback bar. Zero hides it. |
| `preview.Position`, `preview.IsPlaying` | Read this preview’s local playhead in seconds and its playback state. Use `Seek(seconds)`, `Play()` and `Pause()` to control it. Keep seeks within the duration. |

Draw the entire frame on each call. Playback uses elapsed time and can skip intermediate redraws. Store transient interaction state in instance fields. Hiding the preview releases its worker and pauses playback. Reopening the same panel restores its playhead with a fresh script instance. Changing selection, reloading code or revoking trust invalidates previous requests.

Each Inspector remembers a script version only after it has displayed the first frame. If a new version fails to compile or throws on its first draw, the Inspector can run the previous working version against the current asset. A short notice identifies the fallback. The Console records the error. A successful first frame clears the notice and replaces the saved version.

Fallback requires the same asset, source script and active trust grant. It never restores a missing asset or a removed editor. Revoking trust stops playback and clears the remembered versions.

The preview API accepts drawing and local playback changes only. It exposes no project editing commands. Changes to objects loaded in the worker stay local. Project scripts remain trusted C# code with the worker process’s operating system permissions. Worker isolation does not sandbox arbitrary file I/O. See [editor windows](editor-windows.md) for editing workflows.
