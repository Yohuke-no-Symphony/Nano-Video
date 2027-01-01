# Note and spectrum effects

English · [简体中文](music-effects.zh-CN.md)

Start with a [built-in template](../templates/README.md) or a [standalone node group](../node-groups/README.md) and choose your analysis source. Media inputs can branch. [Track grouping](note-groups.md) affects only nodes downstream of its branch.

| Node | Input and layout |
| --- | --- |
| Circular spectrum | Spectrum data controls segments. Notes can supply a bar pulse. |
| Grouped note bars | Layout follows groups and track polyphony, falling back to source track order. |
| Chapter stage | Uses the scene title, time and spectrum. Keeps the full title by default. |
| Curved light trails | Columns follow polyphony within each group. You can set a minimum count. |
| Mirrored spectrum | Works with spectrum alone. Connecting notes makes group activity affect glow in the corresponding area. |

Foreground layers fit proportionally at the center. Backgrounds fill the frame proportionally. Use `"Viewport": "Stretch"` in node `Settings` to preserve older stretched layouts. The default drawing script reads `FrameContext.CanvasWidth` and `CanvasHeight`.

## Replace music and follow beats

Right-click an audio clip and choose **Replace music**. Live inputs pointing at a track or clip follow the change. For inputs reading the old file directly, choose each one to redirect. Selected controllers read the active clips on the soundtrack. Graph audio input changes apply only to the current instance. Unchecked inputs keep reading the original file. When users of a shared controller make different choices, followers get an independent track source. Listed baked ranges keep their original values.

Clips, chapters and keys stay put by default. First right-click one and mark it to follow beats when replacing music. Marquee-select across rows to mark multiple clips or keys in one action. Use the command again to clear a mark. You can close the dialog and choose another source. Marks clear on confirmation or a timeline switch.

The dialog compares timeline times before and after beat matching. Clips move by start time and keep their duration. Explicitly selected keys map once from their original timeline time. Unselected keys keep their clip-local time. With first beats at zero, replacing 120 BPM with 96 BPM moves a clip from second 4 to second 5. A marked key at local time 0.4 moves to global 5.5 and local 0.5.

Mapping uses adjacent actual beats, source in points, audio offsets and playback rate. The whole move cancels if either point lies outside reliable beat coverage or the destination conflicts with a chapter, clip, key or transition. Correct the beats, make room or choose to replace music only.

## Custom styles

The layout switch time for grouped bars is in seconds and defaults to 0. Enter a JSON object under advanced style for a separate opening layout, or clear it to restore the generic layout. This example splits the title and sets the band count. Each node reads only its relevant fields.

```json
{
  "SplitTitlePrefix": true,
  "Bands": 48
}
```

The node stores `NoteStyle` as a JSON string in its settings. All fields are optional.

| Field | Meaning |
| --- | --- |
| `SplitTitlePrefix` | Draw the prefix separately at the title separator. |
| `Bands` | Segment count for circular or mirrored spectra. Defaults to the input band count. |
| `HoldSeconds` | Trail hold time. |
| `Groups` | In layout order, set `AdditionalColors`, `LabelRows` and `HideFinished` for groups that end before the switch. |
| `Tracks` | In source order, set sort order, color index, duration factor, spacing, pitch scale and row height. `IntroY` and `IntroLift` can set initial positions. |
| `IntroLabels` | Row labels before the switch. Each object has zero-based `Group` and `ColorIndex`, `Y`, `Lift` and an optional `Name`. |
| `Lift`, `LiftStart`, `LiftEnd` | Vertical offset in the opening layout and transition start/end in seconds. |

Style indices follow drawing order. Review position-based overrides after reordering groups or source tracks. Edit ordinary names, base colors and minimum column counts in the groups dialog.
