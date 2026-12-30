# Track time, mixing and independent sampling

English · [简体中文](tracks.zh-CN.md)

Each [timeline](timelines.md) stores tracks, groups, clips, markers and a range. Tracks and timelines can share media. Drop a file into **Project** to register it. Drop it onto a track to create a clip.

## Separate the sound you hear from the data driving the picture

To hear a full song while driving particles with drums, put the song and drums on two standard tracks. Keep the song audible and mute the drums. In the effect instance's properties, bind audio input to the drum track. Changing song volume affects playback and export while the original drum signal drives the visuals.

- Selecting master audio during project creation adds an audio clip. The first audio placed in a blank project sets its asset `MasterId`. An existing destination track keeps its mix settings.
- Mute and solo apply across a track and its ancestor groups. Any mute excludes the track. If any track or group is soloed, only unmuted tracks soloed directly or by an ancestor remain. You can mute clips individually. Picture visibility and audio mute are independent.
- Video with sound uses a single clip with sound on by default. Adjust volume, mute or detach audio onto a new track below in the same group. Detaching disables the video's sound and preserves source in, rate and mix. Undo restores both together.
- Generator, filter and transition inputs can bind to tracks, selected clips or assets. Instance bindings override defaults. Clip sampling follows source in and speed. Gaps yield empty data. Direct asset bindings use timeline time. Analysis reads raw signals unaffected by mute, solo or mix gain. See [compositing and bindings](motion.md) for multiple active sources.

## Playback, editing and sampling time

Playback starts at the in point plus elapsed range time. The mix uses the audio clock. Silent playback uses a monotonic clock. Preview subtracts the in point from the absolute position and converts to a range frame. Export advances by frame number. Both pass through `VideoRange.Map` and `TimelineEngine.At`.

Clips cover `[Start, Start + Duration)`. At full timeline position `t`, `Clip.SourceTime(t) = SourceIn + (t - Start) × Speed`. For a clip starting at 0.25 seconds with source in 0 and speed 1, timeline second 1 samples source second 0.75. Trim the left edge to skip the opening. Speed changes sampling position. Visual transitions overlap only the two pictures on that track, leaving other track mappings intact.

## Replace music in place

Right-click an audio clip and choose **Replace music**. Choose project audio, video with sound, a named range or the current source monitor range. Start, length, rate, volume, fades and clip ID stay intact. The dialog checks available duration at the original rate and reports any shortage in timeline seconds. Choose a longer selection if needed.

Setting the new song as master changes only the current timeline's master ID and requires an audio file. Leave this off for sound effects. Replacement affects this clip and its [selected music inputs](music-effects.md). Other timelines keep their references. One undo restores the soundtrack, live sources and chosen timing shifts. Previously imported media remains available.

For example, at normal speed put seconds 60–84 of the file at zero and output second 2 reads source second 62. Alternatively place the whole song at zero and export seconds 60–84 for the same result. Setting both in points applies the offset twice.

## Mixing and analysis caches

`AudioMix` supplies the same 48 kHz stereo floating-point PCM mix to preview and export. Audible clips sharing an asset share random-access PCM. Each sample interpolates linearly at source position and applies clip volume, fades, track gain and every group gain. Clip curves use local time, track and group curves full timeline time. The sum clamps to −1 through 1. Gaps contain zero. Only a single unedited full audio clip matching the export range qualifies for direct copying of a compatible stream.

Spectrum, waveform and energy analysis read the mono [AudioSource](media.md) cache. `AudioSourceCache` reuses PCM by source SHA-256, channel layout, sample rate and decoder rules version. Identical files at different paths can share it. Writes use a temporary file and rename. Reopening checks length and rebuilds incomplete entries. Each load returns an independent handle to dispose. Delete caches only after closing the project and keep the original audio.

## MIDI and event scores

Put MIDI or JSON event scores on any standard track. They provide notes and beats without synthesizing audio or extending output. The desktop pipeline loads the score at zero offset. Clips own movement, trim and speed so queries map time once. A global effect bound to a MIDI track can span multiple visual cuts while sustained notes keep showing. `EventScore.Load` reads JSON. Effects query both formats through `ScorePerformance`. See [track groups](note-groups.md) for bindings, automatic and manual beat sources and assignment rules.

`MidiSource.LoadAsync` reads standard MIDI formats 0 and 1 with pulses per quarter note. Format 2 and SMPTE timing report errors. Missing tempo or meter defaults to 120 quarter notes per minute and 4/4. The tempo map merges all tracks. Notes spanning tempo changes use the corresponding tempo segment at each endpoint. Parsing uses Note On and Note Off. Zero-velocity Note On ends a note. Pedal resonance does not lengthen notes.

- `Tracks` preserves zero-based file track numbers including tempo-only conductor tracks. Velocity is normalized to 0–1.
- `Query(start, end, track)` queries a half-open interval in score seconds, including sustained notes starting earlier. A null track queries all tracks.
- `PositionAt(seconds)` gives meter, tempo and one-based bar and beat numbers. Both numbers are zero before the score. A meter change starts a new bar. Tempo changes preserve the current bar.
- `Bars` enumerates bar lines on demand. `Markers` includes markers and cue points. A direct nonzero offset in `MidiSource.LoadAsync` shifts both along with `Notes` and `Tempos`. `DurationSeconds` keeps the original length. MIDI markers and timeline chapter markers are stored separately.

Run `dotnet test Tests/NanoVideo.Media.Tests -c Release` to check video seeking, mixing, offsets of both signs, sustained notes across tempo changes, meter changes, multiple tracks, same pitch across channels, cache reuse and recovery from corruption.

## Align clip audio with the timeline

Audio clips and videos with enabled sound and an audio stream on standard tracks can show [waveforms and spectra](timelines.md#timeline-audio-views). Silent video, disabled video sound and the outer precomposition do not produce a mixed spectrum. Mute, volume and fades leave source analysis unchanged.

Drawing maps clip start, source in and rate to source time and subtracts the video audio start offset. Before and after the audio, the display stays empty. Moving, trimming, splitting, copying and speed changes reuse source caches. Spectra shift on a logarithmic frequency axis with speed. For example, 440 Hz appears near 880 Hz at double speed. This approximates pitch without resampling filters or mixing effects.
