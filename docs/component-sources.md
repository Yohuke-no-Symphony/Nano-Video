# Component sources

English · [简体中文](component-sources.zh-CN.md)

Declare a `Guid` input and choose its `ComponentObjectKind`. The [Inspector](inspector-api.md) stores the ID selected in the [object field](object-fields.md). A reference to a track keeps that track's ID as playback moves between clips. Read the active sources in `Evaluate` or at each simulation step through [ComponentInputs](../src/NanoVideo.Core/Scripting/ComponentInputs.cs).

| Declaration | Available objects | Read by input key |
| --- | --- | --- |
| `TextTiming` | A text clip or a standard track containing text | `GetTextTiming`, `GetTextTimings` |
| `AudioSource` | Audio or video with audio, a clip with sound or a standard track containing one | `GetAudioSource` |
| `ImageSource` | Image or video, a clip with picture content or a standard track containing one | `GetImageSource` |
| `MidiSource` | MIDI or score asset, a MIDI clip or a standard track containing one | `GetMidiSource` |

`TextTrack` and `TextClip` each accept one type of [text timing source](text-timing.md). Existing project asset declarations such as `Audio`, `Image`, `Texture` and `Midi` keep their original filters. Use `Any` for general object IDs. The timeline belongs to the component's composition instance.

## Read an audio input

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("Analysis/Level")]
public sealed class Level
{
    [Input("sound", "Sound", ObjectKind = ComponentObjectKind.AudioSource)]
    public Guid Sound { get; set; }

    [Output("energy", "Energy")]
    public double Energy { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        Energy = inputs.GetAudioSource("sound")?.Audio?.Energy ?? 0;
    }
}
```

The key is the stable input path, including element IDs for nested lists. `GetMediaSource(key)` works for all three media declarations. The typed methods also check the requested kind. An empty input, a timeline gap or an inactive source returns null. A missing or incompatible binding keeps its GUID and emits a warning. Referenced files still need to be available for loading and [export](export.md).

Blackboard asset variables store project assets only. If the field currently references a track or clip, select a compatible project asset as the default when creating a variable.

## Read the clock and content

- `ObjectId` identifies the selected object. Each item in `Sources` describes an active contribution with `TrackId`, `ClipId`, `ClipKind`, `AssetId`, `SourceTime`, `Speed` and available media information. A direct asset has no track or clip. Generated pictures can have no asset. A transition puts the outgoing clip first until the midpoint, then the incoming clip.
- `SourceTime` is a `VideoTime`. Direct media starts at timeline zero. A clip uses its source in point plus elapsed timeline time multiplied by speed. `Time` follows the sampled stream, including video soundtrack offsets, or the timeline for a mix. Active intervals include the start and exclude the end.
- `Audio` exposes energy, waveform and spectrum. Overlapping inputs mix before analysis. `Notes` contains the notes active at `Time`. Merged scores use timeline coordinates. Picture sources expose timing and media information during property evaluation, before frame composition.
- Snapshots are immutable and rebuilt for the requested instant during preview, simulation replay and export. Use `AssetId` for [asset database](asset-database.md) queries. A prepared component resource can cache project data, while the active clip may change each frame.
