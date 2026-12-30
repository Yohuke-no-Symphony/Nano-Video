# Full project templates

English · [简体中文](README.zh-CN.md)

## Night Voyage sample project

Create [Night Voyage](NightVoyage/README.md) to explore a landscape composition, a portrait variant and a second piece that shares the same title design. The default edition uses built-in effects. The optional programming edition adds a C# component, an editor tool and an HLSL material. Both editions create an independent project with local artwork, test signals and editable timelines.

The sample has its own creation command. The eight templates in `Builtin` remain available for starting a project or applying a layout to an existing piece.

## Built-in templates

Choose a template in **New project** for a complete project. In an open project, double-click a template under **Templates and node groups** to [create a timeline with the current track](../docs/library.md), then switch tabs to compare. All eight templates include nodes, wires, picture output and export settings at 1920 × 1080 and 60 fps. Edit the nodes freely. The original template stays unchanged.

## Master audio only

These six templates draw a dynamic backdrop. Add audio to play them without artwork, a score or scripts. Expand node groups to edit unconnected numeric values directly.

| Template | Try this |
| --- | --- |
| [Neon sunset](Builtin/Builtin.NodeBackdropSunset.nvproj) | Separate layer transforms draw the skyline and reflection. Change the reflection's vertical scale from −0.134 to −0.2 to stretch the light on the water. |
| [Alpine aurora](Builtin/Builtin.NodeBackdropAurora.nvproj) | Mapped volume controls the arc height of the mirrored spectrum. Lower the end of the output range from 95 to 60 pixels to flatten the arc. |
| [Ink wash mountains](Builtin/Builtin.NodeBackdropInk.nvproj) | Cubic smoothing maps volume to opacity from 0.33 to 0.83. Lower the start of the range to dim the spectrum during quiet sections. |
| [Prism tunnel](Builtin/Builtin.NodeBackdropPrism.nvproj) | The two waveforms use vertical scales of 0.108 and −0.108. Increase the magnitudes equally and keep opposite signs for a symmetrical zoom. |
| [Sound wave contours](Builtin/Builtin.NodeBackdropContour.nvproj) | A numeric branch switches particle intensity at volume 0.16. Lower the threshold to trigger the stronger setting during softer passages. |
| [Star trails and eclipse](Builtin/Builtin.NodeBackdropOrbit.nvproj) | A frame variable rotates the ring at 7 degrees per second. The loop makes 24 copies spaced 15 degrees apart. Use 30 degrees for 12 copies. |

## Add scores and artwork

| Template | Bindings |
| --- | --- |
| [Ring and bar spectra](Builtin/Builtin.LibraryRingAndBars.nvproj) | Import the master audio, a score and one image. Optionally choose a separate WAV analysis track on the audio input. Bars follow source tracks by default. Connect [track groups](../docs/note-groups.md) to customize them. |
| [Arcing light trail stage](Builtin/Builtin.LibraryLightTrailStage.nvproj) | Import master audio and MIDI. Assign artwork to the opening in **Picture → Scenes and camera**. Add scenes at the playhead for musical sections and set titles and anchors. Adjust arc height to change both trails and the mirrored spectrum. |

The spectrum works with audio alone. Import artwork and scores into the asset library later and bind them on the corresponding nodes. Grouping rules belong to the graph or effect instance. Next, [insert groups](../NodeGroups/README.md), [try branches and loops](../docs/visual-programming.md) or [save a template](../docs/library.md).
