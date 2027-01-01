# Standalone node groups

English · [简体中文](README.zh-CN.md)

Choose **Node groups** in **Templates and node groups**, then double-click a group or drag it to the canvas. All eight built-in groups omit the final picture output. Connect their layer to your existing layer compositor or picture output. For an empty project, first add **Layers and output → Picture output**.

With a group selected, press Ctrl/⌘ + G to expand or collapse it, or Ctrl/⌘ + Shift + G to ungroup it and keep the internal wires. Select any nodes you want to reuse and click **Save selection** to create a personal version. Each insertion gets new IDs. Editing an instance leaves the library original intact.

| Group | Inputs and use |
| --- | --- |
| [Circular spectrum](Builtin/Builtin.NodeKindRing.json) | Audio drives the ring. A score provides the position in the bar. |
| [Grouped note bars](Builtin/Builtin.NodeKindGroupedBars.json) | MIDI or an event score drives bars arranged by source track by default. |
| [Chapter stage](Builtin/Builtin.NodeKindStage.json) | Dual-window spectrum data and project scenes drive the stage and title. For a background, add artwork and a layer compositor. |
| [Curved light trails](Builtin/Builtin.NodeKindLanes.json) | MIDI or an event score drives individual notes, chords and sustained notes on each track. |
| [Mirrored spectrum](Builtin/Builtin.NodeKindMirrorSpectrum.json) | Works from spectrum input alone. With notes connected, glow responds to activity in each group. |
| [Breathing zoom](Builtin/Builtin.LibraryBreathingZoom.json) | Connect your layer to the layer transform inside the group. A sine wave and range mapping turn time into scale from 0.92 to 1.08. |
| [Audio-driven particles](Builtin/Builtin.LibraryAudioParticles.json) | A branch compares volume to 0.16 and sets particle strength to 1.05 or 0.48. |
| [Waveform reflection](Builtin/Builtin.LibraryWaveMirror.json) | Two waveforms overlap with vertical scales of 0.45 and −0.28. Adjust center Y and vertical offset for canvases other than 1080 pixels high. |

See [project templates](../templates/README.md) for complete arrangements. To wire a graph from scratch, try [motion, color changes and looped copies](../docs/visual-programming.md).
