# MIDI track groups

English · [简体中文](note-groups.zh-CN.md)

## Connect and edit

1. Add **MIDI input** to an effect graph. Assign a default asset, or choose another asset, track or clip on a timeline effect instance.
2. Connect **Notes** to **MIDI track groups**. Connect its output to **Grouped note bars**, **Curved light trails** or **Mirrored spectrum**. Branch from a single input for several independent schemes. Connecting directly to the drawing node preserves source tracks.
3. Select the grouping node and click **Edit default scheme…**. Add groups with names, colors, minimum column counts and optional matching terms, one per line. The first group with a case-insensitive substring match wins. Unmatched tracks appear separately. The project saves names and text for the final video.
4. Choose a source, then assign its tracks to groups on the right. Manual assignments take precedence. Select **Auto** to use the rules again. You can write rules before you have a source. Select and edit each source separately.
5. To change a single instance, select it in the timeline and click **Edit instance scheme…**. Reset the override to inherit graph defaults again. Instances sharing a graph share its default unless they override this node. Editing groups preserves input bindings.

Group IDs stay stable across renaming and reordering, so manual assignments follow the same groups. Assignments are stored by source asset ID. Track fingerprints use notes before speed changes and trimming. After replacing a source, only unambiguous track matches carry over. Review ambiguous tracks in the editor. Editing properties such as the scheme name preserves records awaiting review.

## Sampling and beats

An explicit instance source overrides the graph default. Deleted bindings stay disconnected. For track sampling, source time is the clip in point plus elapsed clip time multiplied by speed. Each active clip uses its own source track and mapping. Select a track from the current timeline in the transport's beat menu. Auto mode shows only unambiguous beats and stays blank for conflicting sources or time mappings. Track selection lasts for the current edit session and resets to Auto when you switch timelines.

An event score in JSON requires positive `duration` and `bpm` values, positive integers for `beatsPerBar` and `bars`, and a `tracks` array. Each track has a `name` and `notes`. A note lists start and end in seconds, pitch and velocity, in that order. Optional `offset` sets the start of the first bar. Scanning skips ordinary JSON. Explicitly importing an unsupported score reports a format error.

## Project files and reuse

- The graph's `NoteGroups` node stores `GroupScheme` in `.nvgraph`. Several downstream nodes can share one output. The instance stores `GroupOverrides` by node ID in `.nvtimeline`.
- A personal template keeps the rules, styles, audio, scores and track assignments. Applying the template to an open project remaps assignments to the new timeline’s copies of the scores. Copying a node group with its assets remaps assignments to the copied assets.
- Rules and layout belong to graphs and instances. When transferring a project, keep the `.nvgraph`, its consuming `.nvtimeline` files and adjacent `.meta` files, along with the sampled media and scores.

See [note and spectrum effects](music-effects.md) for drawing parameters.
