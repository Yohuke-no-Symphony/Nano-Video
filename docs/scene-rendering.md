# Scene evaluation and presentation

[简体中文](scene-rendering.zh-CN.md) · [Module boundaries](architecture.md) · [4K60 measurements](validation/gpu-playback-reuse.md)

## Current implementation

Timeline sampling, assets and simulation determine the content of a frame. A view can draw that frame repeatedly. Redrawing a window must leave script and feedback state unchanged.

| Operation | Clock and requests | Delivery |
| --- | --- | --- |
| Playback | The audio clock defines display intervals. `PreviewCadence` maps each absolute interval index to a source frame. | `FramePipeline` records commands. Metal composites on a separate queue. The window selects a due frame and replays its commands if the texture is still pending. |
| Scrub at any scale | The ruler supplies the target. Each drag keeps one request in progress and replaces the pending target on each move. | Present each completed picture at its own time. Bypass sequential precomposition and adjacent video prefetch. |
| Release | The final source frame takes priority. Resume playback from this position if necessary. | Superseded recordings stop at a safe particle tick or completed root feedback step. An active script exchange finishes before a new target takes over. Closing or hard cancellation still discards partial live state. |
| Export | The job enumerates every target at the requested rational rate. | An independent session outputs frames in order. Preview caps, input coalescing, view transforms and editor overlays have no effect. |

The window and its mirror reuse the same recorded scene while paused. Full resolution retains vector commands when magnified. At 1/2 or 1/4, [PlaybackFrame](../src/NanoVideo.Desktop/Rendering/PlaybackFrame.cs) draws a single transparent image at the selected pixel size, rounding each dimension up. A 1920 × 1080 timeline at 1/4 produces 480 × 270 pixels. The view scales that image and draws editing controls independently. Auto returns to full resolution when stopped. Simplified playback can omit trails and glow while keeping all particle simulation steps.

[Recording](../src/NanoVideo.Pipeline/FramePipeline.Composition.cs) passes the seek signal and source video cache to child compositions. Each instance restores its own clip time and state by path. Warmup can omit independent layers that cannot affect root feedback. All layers participate in the displayed frame. Cancelling in-flight work on every move can starve presentation for an entire drag.

For a full-quality seek, an independent original video can decode while the root advances feedback. A superseded read yields at a decoder boundary. A return to the exact in-flight frame drops only the pending detour. On playback release the scheduler can assign that recording to the first playback slot when the pipeline, generation, lifetime, frame clock and fidelity still match. The audio clock starts after the normal playback queue has been primed.

[Feedback checkpoints](../src/NanoVideo.Pipeline/Shaders/ShaderPlayback.cs) hold the complete current state at original precision. To draw frame N, resume from a tick at or before N − 1. A general snapshot still includes previous inputs for same-frame rendering. The particle simulation keeps all emission events and fixed steps at 120 Hz.

[Video caching](../src/NanoVideo.Pipeline/PreviewVideoFrames.cs) identifies a frame by source instance, decoder backend, resolution and a half-open interval between presentation timestamps. Each asset version loads a fresh source. Scrubbing uses a separate budget from scaled proxies. The full-resolution cache grows on demand up to 1/64 of the process memory allowance across the composition tree. It keeps up to 256 BGRA intervals. Native source planes and up to eight skipped decoder frames share those bytes. Larger frames still decode. Eviction releases only the cache reference. Recordings and Skia retain their own readers. A cache hit still evaluates scripts, cameras, materials and the final composition at the requested time.

While media loads, the editor prepares fonts and weights referenced by timeline text. It uses the session font cache and leaves room for on-demand faces by skipping candidates that would require eviction. Active frames can keep using cached fonts while a variable font is prepared.

A material input can reuse an immutable raster when the image, placement, transform, sampling mode and size match. The renderer associates each input binding with an immutable image version. Vulkan reuses an upload only after the matching batch has completed. The material still runs for each new frame. Transfer diagnostics count bytes and CPU time spent preparing uploads and waiting for fences.

[Metal precomposition](../src/NanoVideo.Desktop/Rendering/MetalPlaybackCompositor.cs) publishes a full canvas. Check the audio clock at submission. For a due frame, let the window replay the commands without starting a second render. Main and mirror views borrow textures independently. Reuse waits for the last reader. Magnified vectors and transformed views retain the original commands. Intermediate HLSL results stay in Vulkan. The last pass still uses [copyImageToBuffer](../native/rendering/renderer.cpp) and [a fence wait](../native/rendering/history.h). Measure both transfer and synchronization on unified memory.

## Measuring rapid scrubbing

Follow the [native window setup](validation/gpu-playback.md#rerunning-the-checks) to build the probe. Point `NANOVIDEO_TRUSTED_CASE` at a local project copy with reviewed scripts. Use a 60 fps timeline at least 32 seconds long and run `"$probe" --trusted-case --scrub-range <sourceSeconds>`. The target is an absolute source time within the timeline range, at least one second after the in point.

The [scrub probe](../tests/NanoVideo.Desktop.Ui.Tests/PlaybackProbe.Range.cs) measures the first jump, then runs six round trips between the target and the in point at quarter resolution with simplified preview and a 24 fps playback cap. Each round issues 120 seeks on the UI thread with an 8 ms delay between requests and releases immediately after the last seek. The longest gap includes the intervals before the first draw and after the last draw up to release. The probe waits for the GPU after drawing by default. Append `--no-wait` to time normal window draw callbacks separately. Neither run measures physical mouse or display latency.

Append `--full` for 30 round trips at full resolution with simplification off, no frame-rate cap and varying release positions. `--rounds=N` changes the sample count. `--particles` adds a particle track to the temporary scene. Use `--uhd` in place of `--trusted-case` for a generated three-pass material. The original 60-input sequence runs with `--trusted-case --scrub`. Add `--resume` to measure the first displayed release frame separately from the first observed transport clock advance. Render-stage metrics may overlap.

## Proposed migration

Generic scenes, cross-backend texture sharing and model import remain future work.

1. **Freeze evaluation results.** Produce a read-only scene snapshot with the project revision, instance path, source frame, transforms, visibility, material parameters and asset revisions. Reuse `VideoRange.Map` and the nested composition time mapping. Views consume the snapshot. An editor camera can navigate the scene with selection outlines and handles. Output preview and export use the authored camera.
2. **Separate drawing from presentation.** Derive passes and resource dependencies from the snapshot. Start with video, text, vectors and HLSL. The delivery contract carries size, color space, alpha convention, orientation, device, completion signal and release rules. Give each view and exporter a reader reference. Wait for producer completion across queues and for all readers before reuse. Keep command replay and CPU rendering available on incompatible devices.
3. **Measure GPU transfer.** Start with a three-pass material on one Metal device. Compare the final readback cost with the cost of synchronizing shared textures. Track video, scripting, history, shaders, queue latency, frame selection and GPU completion separately. Check full-resolution alpha edges, orientation and colors. Count intervals without window callbacks before deciding whether to build a dedicated presentation surface.
4. **Add 3D content.** The engine owns generic meshes, transforms, cameras, depth, skeletal poses and blend shapes. Precompiled modules register FBX, VRM and animation importers and components by stable ID. Import sources and dependencies into project `Assets/` and reference them by GUID. The `.nvpackage` asset package collects and remaps dependencies. Exclude device handles, caches, navigation cameras and local paths from projects and packages. Use the same default registrations for Desktop, CLI, Worker and MCP.
5. **Check timing and occlusion.** Produce color and depth for 3D passes and integrate their output into the 2D layer order. Sample stateless animation at absolute time and restore stateful physics through checkpoints and fixed steps. Compare sequential playback, reverse seeks, retiming, nesting, asset replacement, release and independent export frame by frame. Include CPU rendering, device changes, mirror closure, late textures and window resizing.

Repeat both full-resolution long runs and bidirectional scrubbing at each cutover. Report startup, sustained playback, release latency and misses separately. Retain the current path until image quality, timing and resource ownership pass comparison.
