# Full project templates

English · [简体中文](README.zh-CN.md)

## Night Voyage sample project

Create [Night Voyage](NightVoyage/README.md) to explore a landscape composition, a portrait variant and a second piece that shares the same title design. The default edition uses built-in effects. The optional programming edition adds a C# component, an editor tool and an HLSL material. Both editions create an independent project with local artwork, test signals and editable timelines.

## Openers and transitions

Expand **Video effects** in **New project** to choose a template, or double-click it under **Templates and node groups** to [copy its active timeline](../docs/library.md) into an open project. Each of these four templates runs for 10 seconds at 30 fps. They use built-in layers, require no external media and start silent.

Import your videos into **Project**. Select a sample shot on the timeline and choose the video under **Content → Source**. Replacing the content keeps the timing, transform keys and transitions. A shorter video holds its last frame. To change a title, select the text clip and edit its content.

| Template | How to customize it |
| --- | --- |
| [Cinematic opener](Builtin/Builtin.VideoCinema.nvproj) | Replace **Shot A**, edit the title and subtitle and adjust the top and bottom matte keys. Toggle the warm light leak separately. |
| [Snowfall opener](Builtin/Builtin.VideoSnow.nvproj) | Replace **Shot A** and hide **Sample scenery** to remove the moon and mountains. Adjust emission and wind on **Snow particles**. |
| [Ribbon transition](Builtin/Builtin.VideoWipe.nvproj) | Replace **Shot A** and **Shot B**. A push transition crosses the cut at 5 s. The ribbons above it have independent position keys and colors. |
| [Vertical speed cuts](Builtin/Builtin.VideoVertical.nvproj) | Replace shots A, B and C on a 1080 × 1920 timeline. A slide at 3 s and a zoom blur at 7 s are accented by streaks and rings. |

When retiming a transition, move its overlay clips with it. For a single transition on an existing cut, drag a preset from **Built-in presets** onto the cut.

## Music visualization

Expand **Music visualization** in **New project**. This category starts collapsed. The eight visualizers include editable graphs at 1920 × 1080 and 60 fps.

### Dynamic backgrounds

These six templates can display their backdrops without sound. To drive them with audio, place an audio clip on a track and select that track as the effect’s sampling source. Expand node groups to edit unconnected numeric values directly.

| Template | Try this |
| --- | --- |
| [Neon sunset](Builtin/Builtin.NodeBackdropSunset.nvproj) | Separate layer transforms draw the skyline and reflection. Change the reflection's vertical scale from −0.134 to −0.2 to stretch the light on the water. |
| [Alpine aurora](Builtin/Builtin.NodeBackdropAurora.nvproj) | Mapped volume controls the arc height of the mirrored spectrum. Lower the end of the output range from 95 to 60 pixels to flatten the arc. |
| [Ink wash mountains](Builtin/Builtin.NodeBackdropInk.nvproj) | Cubic smoothing maps volume to opacity from 0.33 to 0.83. Lower the start of the range to dim the spectrum during quiet sections. |
| [Prism tunnel](Builtin/Builtin.NodeBackdropPrism.nvproj) | The two waveforms use vertical scales of 0.108 and −0.108. Increase the magnitudes equally and keep opposite signs for a symmetrical zoom. |
| [Sound wave contours](Builtin/Builtin.NodeBackdropContour.nvproj) | A numeric branch switches particle intensity at volume 0.16. Lower the threshold to trigger the stronger setting during softer passages. |
| [Star trails and eclipse](Builtin/Builtin.NodeBackdropOrbit.nvproj) | A frame variable rotates the ring at 7 degrees per second. The loop makes 24 copies spaced 15 degrees apart. Use 30 degrees for 12 copies. |

### Add scores and artwork

| Template | Bindings |
| --- | --- |
| [Ring and bar spectra](Builtin/Builtin.LibraryRingAndBars.nvproj) | Bind audio, a score and an image to the corresponding inputs. Optionally choose a separate WAV analysis track on the audio input. Bars follow source tracks by default. Connect [track groups](../docs/note-groups.md) to customize them. |
| [Arcing light trail stage](Builtin/Builtin.LibraryLightTrailStage.nvproj) | Bind the audio and MIDI inputs. Assign artwork to the opening in **Picture → Scenes and camera**. Add scenes at the playhead for musical sections and set titles and anchors. Adjust arc height to change both trails and the mirrored spectrum. |

Binding just the audio input activates the spectrum. Import artwork and scores into the asset library later and bind them on the corresponding nodes. Grouping rules belong to the graph or effect instance. Next, [insert groups](../node-groups/README.md), [try branches and loops](../docs/visual-programming.md) or [save a template](../docs/library.md).
