# Object fields in the Inspector

English · [简体中文](object-fields.zh-CN.md) · [Workbench panels](workbench-panels.md) · [Component sources](component-sources.md)

Click the circle beside a field to choose a reference. A field that accepts both sources has **Project** and **Current timeline** tabs. It opens on the source of the current reference. A field with one legal source omits the tabs. A page with no matching objects stays available.

| Choose | What the reference follows |
| --- | --- |
| Project asset | The source file, with time measured from timeline zero. |
| Track | Compatible clips active on that track at the evaluation time. |
| Clip | One instance, including its trim, source in point and playback speed. |

Search by name or path. Use the type filter or enter `t:Clip` to narrow the list. The details include the project path or track hierarchy and the clip’s start and end times. Arrow keys move through results. Enter or a double-click confirms. Escape cancels. Browsing leaves the document and undo history unchanged.

## Navigate or assign

- Click the field to scroll to and highlight the linked item. The Inspector selection and playhead stay in place. Double-click to open the asset or select the track or clip and inspect its properties.
- Drag a project item onto the field, or use the dotted grip next to the track controls or at the right of a clip title. Dragging the grip keeps the current selection. Ordinary clip movement, trimming and track reordering use the rest of the item. Zoom in or use the circle for a narrow clip.
- The field checks the object type and project session at assignment. A clip retains its own ID. A project-only field rejects a clip even when its underlying asset would qualify. Inside a composition, time-based references stay on the timeline being edited.
- Missing or incompatible references keep their IDs until replaced or cleared. Where applicable, restoring a graph default, explicitly disconnecting an input and removing an override remain separate actions.

## File actions

Create or import files in the Project panel. To use one, drag it onto the field or click the circle. Single-click a field to reveal the asset without changing the inspected object. Double-click to open it. A [motion reference](rig-animation.md) opens the motion editor directly.

Commands that use the current selection are on the corresponding menu.

- For an empty or missing graph, open the component’s **⋯** menu and choose **Create and assign graph**. The graph type follows the component slot.
- To save a pose or extract an animation, use the character clip’s **Content ⋯** menu.
- To edit a generated sub-asset independently, right-click it in the Project panel and choose **Extract as standalone asset**. Existing references continue to point to the imported output.

## Music outputs

An unbound numeric script input shows its value and a link button. Choose an output to replace the editor with a single field showing the controller and output. Hover to read the current value, or expand the current frame debugger. Double-click to edit the controller.

Use the circle to switch outputs or return to manual and keyframed values. Selecting **Peak** instead of **RMS** on the same controller keeps the mapping. The selection stores the controller ID and output together. Dropping a track or clip cannot choose an output. Unlinking leaves the manual value and animation keys intact. Multi-step property drivers keep their existing stack editor, operations and bypass intervals.
