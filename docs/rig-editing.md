# Edit bones and motion keys

English · [简体中文](rig-editing.zh-CN.md)

Double-click a `.nvrig` to edit its binding or a `.nvanim` to edit its keys. Each workspace reuses one rig editor, one animation editor and one controller editor. The tab stays in place while its filename changes inside the panel. Each asset retains its draft and undo history. Closing the panel prompts for all unsaved drafts. See [rig animation](rig-animation.md) for importing artwork and applying controllers.

A pose is a zero-duration `.nvanim`. Its keyed channels hold the values at zero. An empty pose preserves the binding. Select a file to [preview it in the Inspector](inspector-previews.md). Drop a different rig to audition the matched channels. Double-clicking the motion keeps that preview rig while editing the source keys.

Use the character folder to find its actions, poses and masks. Double-click an assigned mask to locate it on its controller layer. In the animation editor, search channels on the left and edit the current key on the right. Use the bottom transport or Space for local playback. Compact windows move secondary tools into **⋯**. Zoom in on dense runs to edit individual keys.

Use the top tabs to switch between Bone, Mesh, Weights, Constraints and Test pose. Choose tools above the canvas on the left and toggle artwork, wireframe and diagnostics on the right. The Inspector shows settings for the current mode. Expand **Layer slots** in Bone, Mesh or Weights to change images and alternatives. Drag the divider between the two lists to change their heights.

If you try to reorder bones across parents or move a key onto another key, click the warning at the bottom of the workbench to open **Console → History**. Floating editors send their messages to the same workbench.

## Set up the draw order

1. Select a bone and drag a project image onto the slot’s image field or click its circle to choose one. Use the checkmark to replace the base image, or **+** beside the alternatives to add the candidate there. Use **+** above the slots to add a new layer. Lower rows draw over higher rows. Make the instrument, torso, hands and hair separate layers when they must move independently.
2. Drag a row by the grip on its left. Hold Ctrl or Command to extend a selection, or Shift to select a range. Dragging a selected grip moves the group while keeping its internal order. Alt+Up and Alt+Down move a selected row from the keyboard. Bone sorting stays within siblings. To change the hierarchy, use **Parent** in the Inspector. This preserves the bone’s world pose.
3. Search once to filter both lists. A matching bone keeps its ancestors in view. Clear the search to restore collapsed branches. The eye and lock controls operate on all selected rows when the row you click belongs to the selection. Use either filter icon to isolate the selected bones or layers.
4. The eye changes editor visibility locally. **Visible by default** sets the saved layer visibility. Use **Apply** to commit the shared binding after reviewing affected clips. Local preferences remember the selected IDs, zoom, mode, closed branches, panel widths, visibility and locks. The editor rearranges the panels below the preview in narrow windows.

## Check a pose

Release the pointer to finish a rotation. Each drag adds one undo step. In a docked or floating rig, motion or controller editor, **Edit → Undo** and **Redo** use that editor’s history. The default shortcuts are Command+Z and Shift+Command+Z on macOS, or Ctrl+Z and Ctrl+Shift+Z on Windows and Linux. **Test pose** keeps a separate, temporary history. Resetting the pose clears that history and leaves the binding edits intact.

**Free transform** moves a joint when dragged at the base and adjusts length and rotation at the tip. **Move**, **Rotation** and **Scale** constrain the operation to one property. Scale changes bone length. In **Constraints**, select a child to add a two-bone IK constraint. In **Test pose**, move an IK target or rotate a free bone to inspect the deformation. Reset to the bind pose to clear temporary overrides.

Use **Weights** to paint within the selected layer. Choose a bone and enable the heatmap. Blue shows weak influence and red shows strong influence. Choose **Add**, **Erase** or **Smooth** above the canvas, then drag with the left button. The selected tool stays active until you choose another. **Smooth** blends neighboring weights inside the brush radius. The **Whole mesh** commands affect every vertex in the selected slot. Locked influences retain their share during normalization. If all other weights are locked, the selected weight can only fill the remaining space. Unlock at least one more influence to redistribute the weight.

In the **Brush** section on the right, drag the **Strength** label horizontally or type a value from 0 to 1 and press Enter. The default is 0.25. The effect is strongest at the center and fades toward the edge. Repeated passes accumulate, so try 0.05 for fine adjustments. To set an exact value for one vertex, edit **Weight** under **Weights**.

| Overlay | What to inspect |
| --- | --- |
| Wireframe | The active layer has a bright outline. Other visible layers have faint lines. In Mesh and Weights, only the active layer has editable vertices. Use the layer filter to isolate the selected layers. |
| Bone influence | Shading shows the selected bone’s influence across visible layers. Check for unintended coupling between a hand and the torso. |
| Inspect mesh | Red triangles have reversed orientation or collapsed. Orange triangles exceed the stretch limit. Purple rings identify invalid or missing weights. |
| Stretch limit | The largest local stretch ratio compares the posed triangle to the bind triangle. A value of 1.5 flags stretches above 50 percent. A rigid rotation has a ratio of 1. |

Use the wheel to zoom, drag with the middle button to pan and press Home to reset. Escape cancels an active gesture. Invalid bindings retain their editable draft and block **Apply**.

## Record and retime an action

Select a property channel on the left. Choose a time with the ruler, the time field, the frame buttons or the previous and next key buttons. The frame step uses the project frame rate. Loop and playback speed affect preview only.

- With recording off, adjust a value in the Inspector and press **Set keyframe**. Double-click an empty position on the sheet to sample a key.
- In the animation and controller previews, use the wheel to zoom, drag with the middle button to pan and press Home to reset. Panning over an IK handle leaves keyframes unchanged.
- With recording on, change a value in the Inspector or drag a joint origin, bone tip or IK target in the preview. The nearest handle wins. When handles are equally close, the selected channel has priority. Hold Shift to prefer a joint origin in a tie. A drag previews the pose, releases to a single undo entry and cancels with Escape or capture loss.
- In **Dopesheet**, click a key or drag a box around several keys across rows. Shift, Ctrl or Command extends the selection. Drag horizontally to move the selected keys together. Overlapping a key already on the same channel rejects the entire edit. Use Ctrl or Command with C and V to copy and paste relative to the playhead. Delete removes the selection. The clipboard belongs to the current motion editor.
- In the curve view, drag a point vertically to change one component. X and Y share the same key time and have separate Inspector columns. Each column enables the incoming slope when the preceding key uses cubic interpolation and the outgoing slope when the current key uses cubic interpolation. Slopes are measured in units per second.
- Roll the wheel over the time area to zoom around the pointer. Drag with the middle button to pan without moving keys or the playhead. Shift-wheel also pans horizontally. Scroll the left labels to browse rows. Press F to fit the duration. The magnet snaps ruler gestures and dragged keys to frames.

**Save** updates the shared motion. **Apply to selected clip** assigns the saved asset to the selected character clip. Clip-local overrides and timeline keys take precedence over the shared action. See [project editor windows](editor-windows.md) for reusable AXAML controls.
