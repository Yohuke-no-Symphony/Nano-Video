# Animate a layered 2D character

English · [简体中文](rig-animation.zh-CN.md)

A character asset holds the shared bind pose, bones, image slots, weighted triangle meshes and two-bone IK constraints. Every character clip has its own transform, source time, animation, pose and local edits. The built-in editor works with project scripts disabled.

For detailed editor controls see [Rig editing](rig-editing.md) and the [Animator editor](animator-editor.md).

## Bind artwork

1. Import the layers into **Assets**. For automatic alignment, export each layer from the same canvas with transparent margins. In the project panel choose **Create → 2D character**. A new rig adopts the composition dimensions. Double-click the rig or choose **Edit binding** on a clip to open the dockable **2D Rig Editor**. Reopening an asset focuses the existing draft.
2. In **Bone**, drag a joint to position it and its tip to set length and angle. Use **+** to add a child at the selected bone's tip and **−** to remove a bone. Drag the handle to reorder bones. Reparenting preserves the bind transform and rejects cycles. Position is measured from the parent's origin in its local axes. Canvas coordinates start at the upper left, with positive Y down. Positive rotation is clockwise in degrees. Min and max angles limit deviations from the bind pose.
3. Select a bone and an image, then use **+** in the layer list. The initial quad spans the character canvas. Later slots draw over earlier ones. Drag the handle to reorder layers. Use **−** to remove the selected layer. Name slots and bones so that another rig can match them. Attach alternative images for expressions and hand shapes. All alternatives share the slot's mesh and UVs.
4. In **Mesh**, choose grid columns and rows and generate a mesh. This replaces the selected mesh and binds it to the selected bone. Move vertices to fit the outline. **Opacity** for the selected vertex ranges from zero to one and defaults to one. To feather a cut edge, set the outer vertices to zero and leave an adjacent row at one. Opacity interpolates over each face and multiplies the texture and layer alpha. Choose **Insert** above the canvas. Inserting inside a face splits it, while inserting on a shared edge splits both adjacent faces. Deleting a vertex removes its incident faces. Choose **Toggle face** and pick three vertices to add or remove a face. Undo restores the previous mesh. The editor reports invalid face and vertex indices and prevents applying an invalid draft.
5. In **Weights**, start with **Auto weights**. Blue marks low influence of the selected bone and red marks high influence. Choose **Add**, **Erase** or **Smooth** above the canvas and drag with the left button. You can also enter a vertex weight. Protect individual influences with **Lock bone weights**. Smoothing uses neighboring vertices. Normalization distributes the remaining weight among unlocked bones. Each vertex must have finite nonnegative weights totaling one.
6. In **Constraints**, select a child and choose **Add two-bone IK**. The parent joint, child joint and child tip form the chain. Move the target and adjust bend direction and weight. A weight of zero leaves the forward pose intact. **Test pose** lets you drag targets or rotate bones on the canvas without changing the binding. Orange targets indicate a reach or joint-limit problem. Use **Bind pose** to reset the test.
7. Use the wheel to zoom, drag with the middle button to pan and press Home to reset the view. Wireframe shows every visible layer. Isolate the selected slots to hide the rest. Each edit drag adds one draft history entry. Panning leaves the draft unchanged. Escape or losing capture cancels the drag. **Apply** lists affected clips and commits the shared changes together. **Discard changes** restores the last applied state. Closing a dirty editor prompts for a decision. Canceling project closure keeps pending drafts. The local workspace remembers selection, zoom, mode and visibility when reopening a project. Unapplied artwork changes stay in memory.

## Animate an instance

Right-click the rig and choose **Insert character**. Select the clip and drag a target or a bone tip in the main preview. **Key on drag** writes a key at the playhead. With it off, unkeyed channels get a clip-local constant. Existing curves still receive a key. Release commits once. Escape or lost capture restores the previous frame. Guides stay out of the rendered picture.

Expand the clip's channels on the timeline or select a **Rig channel** in the main content Inspector. Use **Image index** zero for the base image and one onward for alternatives. Use step interpolation for discrete switches. Opacity and IK weight range from zero to one. A slot can appear between other character layers. To put an independent foreground object over part of a character, place it on a higher timeline track.

In **Content ⋯**, **Save current pose** captures the evaluated controls as a zero-duration motion. **Extract animation** saves the clip's local rig curves and constant overrides over its duration. Both commands create `.nvanim` sub-assets. Expand the character in the Project panel and double-click a motion to preview it in the rig editor. Scrub a timed motion or choose **Edit** to change its keys. Double-click the clip's **Animation** reference to edit a motion or controller directly.

Use **Pose** to set the starting values for another clip. The picker lists only static poses. **Animation** also accepts timed motions and controllers. For example, assign a resting pose to **Pose** and a wave to **Animation**. The wave changes the keyed channels while the other channels keep their resting values. For a different rig, the mapping window proposes stable IDs or unambiguous names within each type. Assign a distinct target for every referenced bone, constraint and slot. The mapping preserves numeric values in rig pixels and angles, so check the result when proportions differ.

The evaluation order is bind defaults, pose, motion or controller, instance overrides, clip keys and bound property edits. IK solves after those controls are sampled. If a shared motion seems to have no effect, check the clip for overrides and keys on the same channel. Changing primary content saves edited rig channels, timing and references so they can be restored or discarded from the Inspector.

## Create motions and a layered controller

Assign a motion directly to a clip for a single set of curves. To switch between two arm motions while the body keeps breathing, create a controller.

1. Right-click the character and choose **New motion**. Set **Duration**, select a channel and scrub or enter the local time. Drag with the middle button to pan the motion timeline without moving the playhead. Set **Value** and **Interpolation**, then choose **Set keyframe**. Repeat for the remaining keys and click **Save**. Create three motions on the same character named Rest, Raise and Breathe. To revise a motion, right-click it and choose **Edit motion**, or double-click to preview it and choose **Edit**.
2. Right-click Rest and choose **New controller**. In **Rig Animator**, set the duration to 4 seconds. The first layer has a state that uses Rest. Select this as the **Entry state**. Choose **+ → Add state** above the graph and select Raise as its **Animation**. You can also start a controller from a character. If it has no available motion, the editor creates an empty one.
3. Move the playhead to 1 second and use **+** in the transition list. Set **From** and **To** to the states using Rest and Raise, respectively. Set **Blend (s)** to 0.2. Preview the arm movement from 1 to 1.2 seconds.
4. Use **+** in the controller layer list, assign Breathe to its entry state and enable **Loop animation** on that state. Click empty graph space to return to layer settings. Enable **Additive** on this layer and set **Weight** to 0.25. Use **Mute** to compare results and drag the handle to change mixing order. Use **−** to remove a layer.
5. Scrub or play the preview and check the active state of each layer. Click **Save**, select a character clip on the timeline and choose **Apply to selected clip**. You can also drop a motion or controller onto **Animation** in the clip Inspector or click its circle to browse. The editor has its own undo history. If external changes conflict with your draft, the editor keeps the draft. Use **Discard changes** to reload when you no longer need it.

Each layer selects its own state. Layers mix from top to bottom in list order. A regular layer moves the current values toward the motion's values by its weight. An additive layer applies a weighted difference from the bind defaults. For example, a 4-pixel downward offset in Breathe at weight 0.25 moves the previous result down one more pixel. **Image index** switches at the halfway point of a blend. Muted and zero-weight layers contribute no movement but still require their referenced motions.

## Understand time and transitions

- **Static poses** have a duration of zero. Record or edit a single key at time zero on each channel. Playback and looping always sample those values. To animate a pose, set a positive duration. If any clip uses it as its base pose, including a suspended character, change that reference first. To return to zero duration, remove all keys away from time zero.
- **Controllers** keep their own positive duration. A controller created from a static pose starts at one second. A static state reports normalized time zero. A normalized exit time adds no wait and a fade measured in source cycles takes zero seconds. Use a fade in seconds for a gradual transition from a pose.
- **Clip time** determines source time in seconds as `SourceIn + (timeline time − clip start) × Speed`. Trimming the left edge or splitting advances the source in point. Stretching changes playback speed and rescales local curves. **Loop animation** on the clip wraps at the duration of its motion or controller. Otherwise playback holds the end value.
- **Timed transitions** run on the controller clock `t`. A transition takes effect if **From** matches the current state or is **Any state**. The controller skips unmatched transitions. Each layer requires strictly increasing start times and nonoverlapping blends that finish within the controller duration. A zero-length blend switches immediately. Longer transitions ease between the two motions. You can seek directly to any time.
- **State time** normally starts on entry, so the motion samples at `Offset + (t − entry time) × Speed`. **Sync to source time** uses `Offset + t × Speed`. For a state entered at 1 second with a motion in point of 0.1 seconds and speed 1.5, the sample at 1.5 seconds is 0.85 seconds into the motion, or 2.35 seconds with sync enabled. The state's **Loop animation** setting then determines whether the sample wraps at the motion's duration or holds the end value.

## Drive a controller from a clip

1. Create a Float, Int, Bool or Trigger parameter in the [Animator editor](animator-editor.md). Give it a unique name. Clips and transitions refer to its GUID so renaming it leaves bindings intact.
2. Select a character clip and open **Controller parameters**. Editing an inherited value creates a constant override on this clip. Expand a curve or external binding to edit its details. The collapsed row summarizes the source or key count. Choose a constant, curve, timeline blackboard variable or scalar component output. Use **+** to add a key at the current controller time and **−** to remove the selected key. Set the time, value and interpolation for Float keys. Discrete parameters hold the previous value. A curve uses its fallback before the first key. Inactive components use the fallback too.
3. Supply whole numbers for Int, and 0 or 1 for Bool and Trigger. A rising input edge queues one Trigger. It stays pending until a matching transition consumes it or a component resets it. Holding the input high does not repeat the event. Use **Reset to controller default** to remove an override. Missing sources can be reassigned in place. Switching to another controller clears the previous controller's bindings on that clip.

For word-driven motion, expose a number from a component reading `frame.Text` or `inputs.GetTextTiming(key)`, then select its output in the Inspector. Components can also issue commands during `Evaluate(FrameContext frame, ComponentInputs inputs)`. This example uses Float `Energy`, Int `Section`, Bool `InChorus` and Trigger `Accent`. It reads the Boolean variable `Chorus` from the current timeline instance's [blackboard](motion.md).

```csharp
inputs.Animator.SetFloat("Energy", frame.SourceProgress);
inputs.Animator.SetInteger("Section", frame.Chapter.Index);
if (frame.Blackboard.TryGetBoolean("Chorus", out var chorus))
{
    inputs.Animator.SetBool("InChorus", chorus);
}
if (frame.ClipSeconds.TotalSeconds is >= 0.1 and < 0.2)
{
    inputs.Animator.SetTrigger("Accent");
}
else
{
    inputs.Animator.ResetTrigger("Accent");
}
```

Each call accepts a parameter GUID or a case-insensitive name. The default target is the component's own clip. Use `inputs.Animator.For(inputs.Objects["actor"])` to target another bound character clip. In stateful components, run the simulation in `Initialize` and `Advance` and issue commands in `Evaluate`.

For a track component, always select a character clip with `For`. If the target has no active controller with parameters, the player ignores the write and reports the first occurrence for that component and target in each composition instance. Preview and export continue. When a controller has parameters, a missing parameter or a type mismatch still causes an error during evaluation.

At each controller tick the player starts with controller defaults, samples the clip bindings and applies commands in component order. The last write to a parameter wins. Float, Int and Bool writes override the binding until another write or a new controller cycle. `SetTrigger` sets a pending event and `ResetTrigger` clears it. Calling `SetTrigger` again on a later tick can retrigger a consumed event.

`frame.Blackboard` is a read-only snapshot. Use `TryGetNumber`, `TryGetBoolean` or `TryGetEnum` with a variable name or GUID. `inputs.Animator` accepts writes only. To check the final value after transitions, use the clip Inspector or read `RigFrame.Parameters` by parameter GUID after evaluation.

## Conditional layers and nested graphs

Timed layers preserve the original absolute transition schedule. Conditional layers test the edges in list order. An edge requires every condition to match and the normalized exit time to be reached. For example, 0.5 allows the transition after half a cycle. Outer **Any State** edges have priority, then local edges run from the deepest active state outward. Enable self transitions to restart an active state. Choose a duration in seconds or a fraction of the source cycle, a target offset in seconds and a linear or smooth fade. Interruption can inspect the source, destination or both in the chosen order. Ordered interruption restricts the candidates to higher-priority edges. An interruption blends from the pose visible at that instant.

A group enters through its default child unless the incoming edge names a descendant. An outgoing edge can target a specific active descendant with `SourceStateId`. A conditional group waits for its child **Exit** before taking an unconditional group edge. On exit, matching parent edges can run at the same tick. If no edge qualifies, the final pose holds until one does. Timed parent edges use their controller timestamps. A root exit holds the pose until the next cycle.

A clip's playback session replays parameter samples from checkpoints on the authored timeline clock. Preview, seeks, range exports and output frame rate changes use that clock. Each loop starts fresh. A restarted selection resets conditional history at the range start. Different clips and nested instances have independent histories. A new project revision invalidates earlier checkpoints. The editor can inspect `RigFrame.Parameters` and each layer's path, normalized time, transition weight and motion weights.

## Blend trees and masks

A state may use one motion, a nested state machine or a blend tree. Simple 1D interpolates between neighboring thresholds. Simple Directional 2D uses the two surrounding directions and an optional center. Freeform Directional 2D supports multiple speeds in the same direction. Freeform Cartesian 2D uses distances in the parameter plane. Direct reads one weight per child with optional normalization. Children can contain more trees. Phase sync calculates the common cycle from the durations, weights and speeds of timed children. Static children contribute to the pose without changing the cycle length. With sync disabled, each child advances at its own speed. Offsets use seconds.

The strongest motion selects each image, rotations follow the short arc, and unanimated channels retain their earlier values. Use a shared mask to weight bones, slots, IK constraints and individual channels from 0 to 1. Descendants inherit the nearest marked bone. A channel setting takes priority over the group weight. The applied influence is the product of the layer weight, resolved mask weight and the contribution of motions that animate that channel.

## Data and rendering

Expand a character (`.nvrig`) to see its motions and poses. A controller (`.nvcontroller`) remains a separate file and stores new masks created in its editor. When grouping existing assets, a mask used by a single controller belongs to that controller, even when several of its layers share the mask. A mask shared across controllers or currently unused belongs to its source character. Standalone motion and mask files remain readable.

Each parent file stores its children in a top-level `SubAssets` array. Each entry contains an independent GUID in `Id`, its filename in `Name`, the complete JSON asset in `Content` and an optional `ImportProfile`. A name such as `Rest.nvanim` identifies a child inside the file. The parent and its `.meta` file move together. Each child keeps its own GUID when the parent moves.

| Asset | Contents |
| --- | --- |
| `.nvrig` | A `RigAsset` with canvas dimensions, bones, slots and constraints. A vertex has a bind-space position, normalized texture coordinates, opacity and bone weights. Three indices form a face. |
| `.nvanim` | A `RigAnimation` with its source rig ID, duration in seconds and typed animation curves. A duration of zero identifies a pose. Multiple states or clips can reuse the same motion. |
| `.nvpose` (legacy) | A `RigPose` with a source rig ID and a channel-to-value map. Saving the project converts each available standalone pose to a zero-duration `.nvanim`, keeps its GUID and backs up the old file and metadata under `backup/`. |
| `.nvcontroller` | A `RigAnimator` with source rig ID, duration, parameters, ordered layers, nested graphs, node positions, transitions, blend trees and references to motions and masks. Older layers default to Timed. |
| `.nvasset` | `NanoVideo.RigMask` stores the rig ID, default weight, object weights and per-channel overrides. Multiple layers and controllers can share the same mask. |

New motions and controllers share the [DataAssetDocument](../src/NanoVideo.Core/Assets/DataAssetDocument.cs) structure. Their `TypeId` values are `NanoVideo.RigAnimation` and `NanoVideo.RigAnimator`, respectively. The `Data` field holds the contents listed above and `Icon` is optional. Legacy `.nvanim` files containing the motion object directly remain readable. Saving an edited motion writes the new structure. Scripts can use the [asset database](asset-database.md) to read both formats by type.

Use `RigChannels` to form keys from local IDs. Bone position and rotation are relative offsets. Target coordinates are absolute in the rig canvas. `RigInstance.PoseId` selects the static base pose. `RigInstance.AnimationId` can reference a motion or a controller. Retargeting a controller to another character maps the channels used across every layer and state.

Enable **Include dependencies** when transferring character clips in an [asset package](asset-packages.md). Selecting one motion with its dependencies includes the source rig and required assets, leaving sibling motions out. Copying a controller with its own masks gives the copies new GUIDs while allowing the existing rig and motions to be reused.

Editable versions retain the original character and its base and alternative images. Render snapshots keep the masks and motions required by all states and collect textures from the character actually bound to the clip. Repair missing motions even if the affected state occurs after the current frame.

The rendering path samples each instance from source time, runs forward transforms and ordered IK constraints, and blends the transformed positions of each vertex. Skia draws textured triangles on raster and GPU surfaces. Mesh indices above 65535 use expanded vertices. The composed layer then follows the ordinary mask, material, effects and transform path.

## Verification

`RigStaticMotionTests` and `RigStaticActionTests` cover conversion, static sampling, phase sync, pose references and key editing. `EditableSubAssetTests` and `SubAssetPackageTests` cover saving, recovery, versions and partial transfers.

`RigConditionalMotionTests`, `RigParameterPipelineTests` and `RigParameterEditorTests` cover nested transitions, masks, parameter bindings, replay and output rates. `RigAnimatorAssetTests`, `RigAnimatorTests` and `RigAnimatorPipelineTests` cover legacy and current motion formats, controller editing, package remapping, out-of-order seeking and export. `RigPipelineTests`, `RigEditorTests` and `RigSurfaceTests` cover rig binding, UI interactions and raster output. On a Mac, set `NANOVIDEO_TEST_METAL=1` to include the Metal comparison. Build the desktop UI test project with `-p:NanoVideoNativeCheck=true` and run the probe with an empty output directory and `--native-rig` to capture the editor and Inspector.

In one Release run of `TwoBoneMeshAgreesWithRasterOnMetal` on macOS arm64, Apple M5 Max and .NET 10.0.15, two translucent layers shared a 16 × 9 grid with an inserted vertex. A moving two-bone target drove 12 frames after warm-up, including full 1920 × 1080 readback. CPU raster averaged 10.877 ms and 25,380 managed bytes per frame. Metal averaged 1.381 ms and 25,376 managed bytes per frame. The last frames had a mean absolute difference of 0.001887 per premultiplied RGBA8 channel. Allocation counts cover the rendering thread only and exclude GPU memory. Whole-project playback and encoding have separate costs.
