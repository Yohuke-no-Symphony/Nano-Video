# Video time and editing

English · [简体中文](video-time.zh-CN.md)

[VideoTime](../src/NanoVideo.Core/Projects/VideoTime.cs) represents an instant, offset or duration in signed double-precision seconds. Pass the timeline frame rate or audio sample rate to conversions as needed.

## Edit a time field

The Inspector shows `350.74133333333333` seconds as `00:05:50.741`. Select **Seconds** in the field menu to inspect the original value. Changing formats, focusing the field or confirming unchanged text preserves its full precision.

- Click a segment. Left and Right select adjacent segments. Up and Down step by the selected unit. Adding a second preserves the fraction beyond the visible milliseconds.
- Drag horizontally to adjust a segment. The timeline Inspector previews changes and records one undo step on release. Press Escape to cancel a drag. Enter confirms an edit.
- Paste `05:50.741`, `00:05:50.741`, `350.741s`, `250ms`, `90f`, `48000smp` or a timecode. An explicit unit overrides the display mode. A bare number denotes seconds in clock mode, frames in frame mode and samples in sample mode.
- Negative offsets and hours above 23 are supported. Each field enforces its own range. An empty selection end follows the end of the source. Empty effect durations are derived from the host.

In the graph editor, beat offsets, clock inputs, particle lifetimes and trail durations use the time editor. An empty clock input on Beat or Oscillator follows animation time. A value of zero fixes the input at the start. Frequencies and normalized phases use ordinary numeric fields.

## Convert and align

```csharp
using NanoVideo.Core.Projects;

var rate = new FrameRate(30000, 1001);
var t = VideoTime.FromFrames(30000, rate);
var seconds = t.TotalSeconds;                         // 1001
var samples = t.ToSamples(48000);                     // 48048000
var exact = VideoTime.Parse("350.74133333333333s");
var clock = exact.Format();                          // 00:05:50.741
var frames = exact.TotalFrames(new FrameRate(30));    // 10522.24
var next = exact.CeilingToFrame(new FrameRate(30));
var aligned = exact.SnapToSample(48000, TimeRounding.Floor);
var span = (next - exact).ToTimeSpan();
```

Use `FromSeconds`, `FromMilliseconds`, `FromMicroseconds`, `FromMinutes`, `FromHours` and `FromTimeSpan` for other units. Totals including `TotalFrames` and `TotalSamples` retain fractions. Integer conversions support `Floor`, `Nearest` (ties away from zero) and `Ceiling`. `FrameRate.CountFrames` counts a half-open output interval. `FrameAt` clamps a seek at the end to the last displayable frame. Variable-rate media use presentation timestamps.

Use `VideoTimeFormat.Timecode` for nominal labels with a colon. `DropFrame` uses a semicolon and requires a rate equivalent to 30000/1001 or 60000/1001. Check `FrameRate.SupportsDropFrame` before offering it. `TryParse` rejects skipped labels and missing rates.

## Scripts and compatibility

```csharp
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("Timing/Delay")]
public sealed class Delay
{
    [Input("offset", "Offset", 0.25)]
    public VideoTime Offset { get; set; }

    [Output("local", "Local time")]
    public VideoTime Local { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        Local = frame.ClipSeconds - Offset;
    }
}
```

The default time drawer works before project scripts are trusted. Nested fields, lists and data assets keep their declared types. A [custom drawer](inspector-api.md) can call `ui.Default()` to render the standard editor. Numeric ports, presets and worker parameters pass seconds. [Component sources](component-sources.md) provide local and source clocks. Keep `IStatefulComponent.Advance(..., double deltaSeconds)` or implement `ITimedStatefulComponent` to receive a `VideoTime` step.

Project v1 JSON keeps numeric seconds, original property names and null semantics. Normalized curves use `EvaluatePosition`. Rig transitions use `FadeDuration` to interpret fixed seconds or a fraction of the state's duration. Text indices, frame numbers and playback speeds keep their original units.

Rebuild extensions compiled against old time members. A getter returning `VideoTime` has a different binary signature from a getter returning `double`. Existing scalar assignments can convert implicitly in either direction. For numeric patterns, generic collections and overloads requiring a specific numeric type, use `time.TotalSeconds` explicitly. For example, write `selection.Time.TotalSeconds switch` when matching numeric constants.
