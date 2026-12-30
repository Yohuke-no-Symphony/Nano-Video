# Scene evaluation and presentation

[简体中文](scene-rendering.zh-CN.md) · [Module boundaries](architecture.md) · [4K60 measurements](validation/gpu-playback-reuse.md)

## Current implementation

Timeline sampling, assets and simulation determine the content of a frame. A view can draw that frame repeatedly. Redrawing a window must leave script and feedback state unchanged.

| Operation | Clock and requests | Delivery |
| --- | --- | --- |
| Playback | The audio clock defines display intervals. `PreviewCadence` maps each absolute interval index to a source frame. | `FramePipeline` records commands. Metal composites on a separate queue. The window selects a due frame and replays its commands if the texture is still pending. |
| Full-resolution scrub | The ruler supplies the target. Each drag keeps one request in progress and replaces the pending target on each move. | Present each completed picture at its own time. Bypass sequential precomposition and adjacent video prefetch. |
| Release | The final source frame takes priority. Resume playback from this position if necessary. | Superseded recordings stop after a complete root feedback step. Closing or hard cancellation still discards partial live state. |
| Export | The job enumerates every target at the requested rational rate. | An independent session outputs frames in order. Preview caps, input coalescing, view transforms and editor overlays have no effect. |

[Recording](../src/NanoVideo.Pipeline/FramePipeline.Composition.cs) passes the seek signal and source video cache to child compositions. Each instance restores its own clip time and state by path. Warmup can omit independent layers that cannot affect root feedback. All layers participate in the displayed frame. Cancelling in-flight work on every move can starve presentation for an entire drag.

[Video caching](../src/NanoVideo.Pipeline/PreviewVideoFrames.cs) identifies a frame by source instance, decoder backend, resolution and a half-open interval between presentation timestamps. Each asset version loads a fresh source. Scrubbing uses a separate budget from scaled proxies. The full-resolution cache grows on demand up to 1/64 of the process memory allowance and 256 intervals across the composition tree. Larger frames still decode. Eviction releases only the cache reference. Recordings and Skia retain their own readers. A cache hit still evaluates scripts, cameras, materials and the final composition at the requested time.

[Metal precomposition](../src/NanoVideo.Desktop/Rendering/MetalPlaybackCompositor.cs) publishes a full canvas. Check the audio clock at submission. For a due frame, let the window replay the commands without starting a second render. Main and mirror views borrow textures independently. Reuse waits for the last reader. Magnified vectors and transformed views retain the original commands. Intermediate HLSL results stay in Vulkan. The last pass still uses [copyImageToBuffer](../native/rendering/renderer.cpp) and [a fence wait](../native/rendering/history.h). Measure both transfer and synchronization on unified memory.

## Proposed migration

Generic scenes, cross-backend texture sharing and model import remain future work.

1. **Freeze evaluation results.** Produce a read-only scene snapshot with the project revision, instance path, source frame, transforms, visibility, material parameters and asset revisions. Reuse `VideoRange.Map` and the nested composition time mapping. Views consume the snapshot. An editor camera can navigate the scene with selection outlines and handles. Output preview and export use the authored camera.
2. **Separate drawing from presentation.** Derive passes and resource dependencies from the snapshot. Start with video, text, vectors and HLSL. The delivery contract carries size, color space, alpha convention, orientation, device, completion signal and release rules. Give each view and exporter a reader reference. Wait for producer completion across queues and for all readers before reuse. Keep command replay and CPU rendering available on incompatible devices.
3. **Measure GPU transfer.** Start with a three-pass material on one Metal device. Compare the final readback cost with the cost of synchronizing shared textures. Track video, scripting, history, shaders, queue latency, frame selection and GPU completion separately. Check full-resolution alpha edges, orientation and colors. Count intervals without window callbacks before deciding whether to build a dedicated presentation surface.
4. **Add 3D content.** The engine owns generic meshes, transforms, cameras, depth, skeletal poses and blend shapes. Precompiled modules register FBX, VRM and animation importers and components by stable ID. Import sources and dependencies into project `Assets/` and reference them by GUID. The `.nvpackage` asset package collects and remaps dependencies. Exclude device handles, caches, navigation cameras and local paths from projects and packages. Use the same default registrations for Desktop, CLI, Worker and MCP.
5. **Check timing and occlusion.** Produce color and depth for 3D passes and integrate their output into the 2D layer order. Sample stateless animation at absolute time and restore stateful physics through checkpoints and fixed steps. Compare sequential playback, reverse seeks, retiming, nesting, asset replacement, release and independent export frame by frame. Include CPU rendering, device changes, mirror closure, late textures and window resizing.

Repeat both full-resolution long runs and bidirectional scrubbing at each cutover. Report startup, sustained playback, release latency and misses separately. Retain the current path until image quality, timing and resource ownership pass comparison.
