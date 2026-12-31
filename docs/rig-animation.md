# Animate a layered 2D character

English · [简体中文](rig-animation.zh-CN.md)

A character asset holds the shared bind pose, bones, image slots, weighted triangle meshes and two-bone IK constraints. Every character clip has its own transform, source time, animation, pose and local edits. The built-in editor works with project scripts disabled.

## Bind artwork

1. Import the layers into **Assets**. For automatic alignment, export each layer from the same canvas with transparent margins. In the project panel choose **Create → 2D character**. A new rig adopts the composition dimensions. Double-click the rig or choose **Edit binding** on a clip to open the dockable **2D Rig Editor**. Reopening an asset focuses the existing draft.
2. In **Bone**, drag a joint to position it and its tip to set length and angle. **Add child** places a new joint at the selected bone's tip. Reparenting preserves the bind transform and rejects cycles. Position is measured from the parent's origin in its local axes. Canvas coordinates start at the upper left, with positive Y down. Positive rotation is clockwise in degrees. Min and max angles limit deviations from the bind pose.
3. Select a bone, pick an image and choose **Add layer**. The initial quad spans the character canvas. Later slots draw over earlier ones. Bring a layer forward or send it backward to change overlap. Name slots and bones so that another rig can match them. Attach alternative images for expressions and hand shapes. All alternatives share the slot's mesh and UVs.
4. In **Mesh**, choose grid columns and rows and generate a mesh. This replaces the selected mesh and binds it to the selected bone. Move vertices to fit the outline. **Opacity** for the selected vertex ranges from zero to one and defaults to one. To feather a cut edge, set the outer vertices to zero and leave an adjacent row at one. Opacity interpolates over each face and multiplies the texture and layer alpha. Inserting inside a face splits it, while inserting on a shared edge splits both adjacent faces. Deleting a vertex removes its incident faces. Pick three vertices to toggle a face. Undo restores the previous mesh. The editor reports invalid face and vertex indices and prevents applying an invalid draft.
5. In **Weights**, start with **Auto weights**. Blue marks low influence of the selected bone and red marks high influence. Drag to increase, Shift-drag to erase, or enter a vertex weight. Protect individual influences with **Lock bone weights**. Smoothing uses neighboring vertices. Normalization distributes the remaining weight among unlocked bones. Each vertex must have finite nonnegative weights totaling one.
6. Select a child and choose **Add two-bone IK**. The parent joint, child joint and child tip form the chain. In **Constraints**, move the target and adjust bend direction and weight. A weight of zero leaves the forward pose intact. **Test pose** lets you drag targets or rotate bones on the canvas without changing the binding. Orange targets indicate a reach or joint-limit problem. Use **Bind pose** to reset the test.
7. Use the wheel to zoom, Alt-drag or middle-drag to pan and Home to reset the view. Toggle art, wireframe or isolation to inspect the selected slot. A drag is one draft history entry. Escape or losing capture cancels the drag. **Apply** lists affected clips and commits the shared changes together. **Discard changes** restores the last applied state. Closing a dirty editor prompts for a decision. Canceling project closure keeps pending drafts. The local workspace remembers selection, zoom, mode and visibility when reopening a project. Unapplied artwork changes stay in memory.

## Animate an instance

Right-click the rig and choose **Insert character**. Select the clip and drag a target or a bone tip in the main preview. **Key on drag** writes a key at the playhead. With it off, unkeyed channels get a clip-local constant. Existing curves still receive a key. Release commits once. Escape or lost capture restores the previous frame. Guides stay out of the rendered picture.

Expand the clip's channels on the timeline or select a **Rig channel** in the main content Inspector. Use **Image index** zero for the base image and one onward for alternatives. Use step interpolation for discrete switches. Opacity and IK weight range from zero to one. A slot can appear between other character layers. To put an independent foreground object over part of a character, place it on a higher timeline track.

**Save current pose** captures the evaluated controls. **Extract animation** saves the clip's local rig curves and constant overrides over its duration. Double-click either asset to inspect it in the rig editor. Scrub the animation slider or reset to the bind pose. Select a pose or animation on another clip to reuse it. For a different rig, the mapping window proposes stable IDs or unambiguous names within each type. Assign a distinct target for every referenced bone, constraint and slot. The mapping preserves numeric values in rig pixels and angles, so check the result when proportions differ.

Source time in seconds is `SourceIn + (timeline time − clip start) × Speed`. Trimming and splitting advance the source in point. Stretching changes playback speed and rescales local curves. Looping wraps shared animation time at its duration. The evaluation order is bind defaults, pose, animation, instance overrides, clip keys and bound property edits. IK solves after those controls are sampled. Changing primary content saves edited rig channels, timing and references so they can be restored or discarded from the Inspector.

## Data and rendering

| Asset | Contents |
| --- | --- |
| `.nvrig` | A `RigAsset` with canvas dimensions, bones, slots and constraints. A vertex has a bind-space position, normalized texture coordinates, opacity and bone weights. Three indices form a face. |
| `.nvpose` | A `RigPose` with its source rig ID and a channel-to-value map. |
| `.nvanim` | A `RigAnimation` with its source rig ID, duration in seconds and typed animation curves. |

Use `RigChannels` to form keys from local IDs. Bone position and rotation are relative offsets. Target coordinates are absolute in the rig canvas. Project resources use GUID references. Transfer them through a project package to include source rigs, referenced images and alternatives.

The rendering path samples each instance from source time, runs forward transforms and ordered IK constraints, and blends the transformed positions of each vertex. Skia draws textured triangles on raster and GPU surfaces. Mesh indices above 65535 use expanded vertices. The composed layer then follows the ordinary mask, material, effects and transform path.

## Verification

`RigPipelineTests`, `RigEditorTests` and `RigSurfaceTests` exercise export, package transfer, UI interactions and raster output. On a Mac, set `NANOVIDEO_TEST_METAL=1` to include the Metal comparison. Build the desktop UI test project with `-p:NanoVideoNativeCheck=true` and run the probe with an empty output directory and `--native-rig` to capture the editor and Inspector.

In one Release run of `TwoBoneMeshAgreesWithRasterOnMetal` on macOS arm64, Apple M5 Max and .NET 10.0.15, two translucent layers shared a 16 × 9 grid with an inserted vertex. A moving two-bone target drove 12 frames after warm-up, including full 1920 × 1080 readback. CPU raster averaged 10.877 ms and 25,380 managed bytes per frame. Metal averaged 1.381 ms and 25,376 managed bytes per frame. The last frames had a mean absolute difference of 0.001887 per premultiplied RGBA8 channel. Allocation counts cover the rendering thread only and exclude GPU memory. Whole-project playback and encoding have separate costs.
