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

The evaluation order is bind defaults, pose, motion or controller, instance overrides, clip keys and bound property edits. IK solves after those controls are sampled. If a shared motion seems to have no effect, check the clip for overrides and keys on the same channel. Changing primary content saves edited rig channels, timing and references so they can be restored or discarded from the Inspector.

## Create motions and a layered controller

Assign a motion directly to a clip for a single set of curves. To switch between two arm motions while the body keeps breathing, create a controller.

1. Right-click the character and choose **New motion**. Set **Duration**, select a channel and scrub or enter the local time. Set **Value** and **Interpolation**, then choose **Set keyframe**. Repeat for the remaining keys and click **Save**. Create three motions on the same character named Rest, Raise and Breathe. To revise a motion, right-click it and choose **Edit motion**, or double-click to preview it and choose **Edit**.
2. Right-click Rest and choose **New controller**. In **Rig Animator**, set the duration to 4 seconds. The first layer has a state that uses Rest. Select this as the **Entry state**. Choose **Add state** and select Raise as its **Animation**. You can also start a controller from a character. If it has no available motion, the editor creates an empty one.
3. Move the playhead to 1 second and choose **Add transition at playhead**. Set **From** and **To** to the states using Rest and Raise, respectively. Set **Blend (s)** to 0.2. Preview the arm movement from 1 to 1.2 seconds.
4. Choose **Add layer**, assign Breathe to its entry state and enable **Loop animation** on that state. Enable **Additive** on this layer and set **Weight** to 0.25. Use **Mute** to compare the results and **Move up** or **Move down** to change the mixing order.
5. Scrub or play the preview and check the active state of each layer. Click **Save**, select a character clip on the timeline and choose **Apply to selected clip**. The clip Inspector also lists motions and controllers under **Animation**. The editor has its own undo history. If external changes conflict with your draft, the editor keeps the draft. Use **Discard changes** to reload when you no longer need it.

Each layer selects its own state. Layers mix from top to bottom in list order. A regular layer moves the current values toward the motion's values by its weight. An additive layer applies a weighted difference from the bind defaults. For example, a 4-pixel downward offset in Breathe at weight 0.25 moves the previous result down one more pixel. **Image index** switches at the halfway point of a blend. Muted and zero-weight layers contribute no movement but still require their referenced motions.

## Understand time and transitions

- **Clip time** determines source time in seconds as `SourceIn + (timeline time − clip start) × Speed`. Trimming the left edge or splitting advances the source in point. Stretching changes playback speed and rescales local curves. **Loop animation** on the clip wraps at the duration of its motion or controller. Otherwise playback holds the end value.
- **Transitions** run on the controller clock `t`. A transition takes effect if **From** matches the current state or is **Any state**. The controller skips unmatched transitions. Each layer requires strictly increasing start times and nonoverlapping blends that finish within the controller duration. A zero-length blend switches immediately. Longer transitions ease between the two motions. You can seek directly to any time.
- **State time** normally starts on entry, so the motion samples at `Offset + (t − entry time) × Speed`. **Sync to source time** uses `Offset + t × Speed`. For a state entered at 1 second with a motion in point of 0.1 seconds and speed 1.5, the sample at 1.5 seconds is 0.85 seconds into the motion, or 2.35 seconds with sync enabled. The state's **Loop animation** setting then determines whether the sample wraps at the motion's duration or holds the end value.

## Data and rendering

| Asset | Contents |
| --- | --- |
| `.nvrig` | A `RigAsset` with canvas dimensions, bones, slots and constraints. A vertex has a bind-space position, normalized texture coordinates, opacity and bone weights. Three indices form a face. |
| `.nvpose` | A `RigPose` with its source rig ID and a channel-to-value map. |
| `.nvanim` | A `RigAnimation` with its source rig ID, duration in seconds and typed animation curves. Multiple states or clips can reuse the same motion. |
| `.nvcontroller` | A `RigAnimator` with its source rig ID, duration and ordered animation layers. Each layer has an entry state, a list of states and timed transitions. Each state references one `.nvanim` from the same source rig. |

New motions and controllers share the [DataAssetDocument](../src/NanoVideo.Core/Assets/DataAssetDocument.cs) structure. Their `TypeId` values are `NanoVideo.RigAnimation` and `NanoVideo.RigAnimator`, respectively. The `Data` field holds the contents listed above and `Icon` is optional. Legacy `.nvanim` files containing the motion object directly remain readable. Saving an edited motion writes the new structure. Scripts can use the [asset database](asset-database.md) to read both formats by type.

Use `RigChannels` to form keys from local IDs. Bone position and rotation are relative offsets. Target coordinates are absolute in the rig canvas. `RigInstance.AnimationId` can reference a motion or a controller. Retargeting a controller to another character maps the channels used across every layer and state.

Enable **Include dependencies** when transferring character clips in an [asset package](asset-packages.md). Editable versions retain the original character and its base and alternative images. Render snapshots keep the motions required by all states and collect textures from the character actually bound to the clip. Repair missing motions even if the affected state occurs after the current frame.

The rendering path samples each instance from source time, runs forward transforms and ordered IK constraints, and blends the transformed positions of each vertex. Skia draws textured triangles on raster and GPU surfaces. Mesh indices above 65535 use expanded vertices. The composed layer then follows the ordinary mask, material, effects and transform path.

## Verification

`RigAnimatorAssetTests`, `RigAnimatorTests` and `RigAnimatorPipelineTests` cover legacy and current motion formats, controller editing, package remapping, out-of-order seeking and export. `RigPipelineTests`, `RigEditorTests` and `RigSurfaceTests` cover rig binding, UI interactions and raster output. On a Mac, set `NANOVIDEO_TEST_METAL=1` to include the Metal comparison. Build the desktop UI test project with `-p:NanoVideoNativeCheck=true` and run the probe with an empty output directory and `--native-rig` to capture the editor and Inspector.

In one Release run of `TwoBoneMeshAgreesWithRasterOnMetal` on macOS arm64, Apple M5 Max and .NET 10.0.15, two translucent layers shared a 16 × 9 grid with an inserted vertex. A moving two-bone target drove 12 frames after warm-up, including full 1920 × 1080 readback. CPU raster averaged 10.877 ms and 25,380 managed bytes per frame. Metal averaged 1.381 ms and 25,376 managed bytes per frame. The last frames had a mean absolute difference of 0.001887 per premultiplied RGBA8 channel. Allocation counts cover the rendering thread only and exclude GPU memory. Whole-project playback and encoding have separate costs.
