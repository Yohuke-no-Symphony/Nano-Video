# Animator editor

English · [简体中文](animator-editor.zh-CN.md) · [Evaluation and assets](rig-animation.md) · [Rig and action editors](rig-editing.md)

Open a `.nvcontroller` in the project panel. Select a layer or parameter on the left, edit the graph in the middle and inspect a state or transition on the right. Narrow floating windows put the graph on top. Save updates the shared controller and edited masks. Applying the saved controller to the selected character clip is a separate command. Check the bone mapping and parameter sources before applying it.

## Organize states

- Drop a compatible `.nvanim` onto the graph to create a state. Drag anywhere on a node to move it.
- Right-click the source state, choose **Make transition** and click the destination. Click the source again for a self-transition. Press Esc, right-click or click empty space to cancel. Start from **Any state** to match any state in the current scope, or connect a state to **Exit** to leave a sub-machine.
- Right-click a state and choose **Set as entry state** to make it the default. You can also right-click the **Entry state** node, choose **Choose entry state** and click the destination.
- Drop a compatible `.nvanim` onto a plain state or motion row to replace its reference, or onto empty list space to add one. Sub-machines and nested blend trees are protected. Drop a compatible mask `.nvasset` onto a layer to bind it.
- Zoom around the pointer with the wheel. Pan with the middle button or Alt-drag. Press F to fit. The asset stores node positions. The local workspace remembers the path, zoom, pan and pane widths.
- Drag an empty area to select a rectangle or add states with a modifier. Right-click to align left, copy, paste or group. Shortcuts include Cmd/Ctrl + C, V, Z and Shift + Z. Copies get new node and transition IDs and retain action references. Only timed events contained inside copied nodes are duplicated because the current scope already owns the original timestamps.
- Double-click a plain state to edit its action or a sub-machine to enter it. Use the parent button to return. Grouping preserves specific source or destination descendants on crossing edges. Edit these endpoints in the transition inspector. Check event order and exit targets after ungrouping.
- Drag row grips to change layer order or conditional transition priority. Alt/Option + Up or Down moves a focused row. See [editor control standards](workbench-panels.md#editor-control-standards).

## Preview and blend

Timed layers use controller seconds. Events with the same directed endpoints share a line with a count. Click the line repeatedly or use the inspector picker to select an occurrence. Drag the marker below the graph to change its time. Hold Shift to snap to project frames. Overlaps and out-of-range events prevent saving. Scrub on the ruler or use the playback slider.

Conditional layers test transitions in order. Create Float, Int, Bool or Trigger parameters and add conditions. All conditions on one transition must pass. Exit time and normalized duration use the length of the source motion. Trigger pulses, preview values and blend-plane previews are local to the editor. Reset clears them. Defaults belong to the controller. Clip inspectors can bind curves, blackboard values and component outputs. State progress, transition weight and motion weights reflect the preview evaluator.

Add a numeric parameter before creating a blend tree in the state inspector. Select 1D, simple directional, freeform directional, freeform Cartesian or Direct. Drop an action on the plane to add a sample. Drag samples to change coordinates or thresholds. Drag an empty area or Shift-drag to preview parameters. Direct mode uses a weight parameter per child. Select a child and click Blend Tree to create or enter a nested tree. Duplicate samples prevent saving.

## Masks

Pick a compatible `.nvasset` in Bone mask or create one. Layers can share masks. Duplicate the mask before editing if only one layer should change. Creating or duplicating a mask adds a project asset that survives discarding the controller draft.

Setting a branch weight clears the overrides underneath it. Indented rows support individual overrides for position, rotation, slot image or opacity and IK target or weight. Highlight mode shows bone weights by stroke width. Masks limit animation writes. Mesh binding and parent transforms still apply. Use weight and deformation diagnostics in the rig editor to investigate unwanted movement.
