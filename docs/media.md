# Media, mixing and independent sampling

English · [简体中文](media.zh-CN.md)

## Tool locations

For source builds follow the [build instructions](../README.md#run-from-source) to prepare dependencies and native libraries. `NanoVideo.Media.Interop` loads `libnanovideo_media.dylib` or `nanovideo_media.dll` beside the app or export worker and checks ABI and linked FFmpeg component versions. Native code decodes audio and video, outputs system audio, encodes video and muxes containers.

`ffprobe` probes assets, queries dual-window spectrum sample rates and checks output. `ffmpeg` runs high-quality audio resampling, prepares export audio and generates test assets. Windows uses matching `.exe` files. Lookup checks the corresponding `NANOVIDEO_FFPROBE` or `NANOVIDEO_FFMPEG` variable, application directory, adjacent `tools/` and `PATH` in order. Missing explicitly specified executables fail immediately.

## Import and video frame selection

Dragging external media to Project copies it into project `Assets/` and registers it. Files already there register in place. Dropping on a general track creates a clip. Video sound joins the mix by default. Detaching audio automatically mutes the video clip. Two clips can reference one video with independent starts and trim ranges.

`MediaProbe.ReadAsync` reads duration, stream types and rotated display dimensions, excluding embedded covers in audio files. `VideoSource.GetFrameAsync` takes mapped source time and selects decoded frames by presentation timestamp. Variable-rate video holds the preceding frame between timestamps. Sequential playback reuses the decoder. Uncached backward seeks and distant jumps decode again from a keyframe. The default 64 MiB cache holds at least two frames to establish display intervals. Closing cancels in-flight requests and releases native sessions and caches.

The native window read returns the next distinct presentation timestamp with the selected frame. Only the last image at a repeated timestamp owns the interval. Older libraries can still determine the boundary with a second read. During scrubbing, a session can reuse exact source intervals and already downloaded color planes. Native surfaces are retained only for supported decoder pools. A superseded read leaves the session open and the next read seeks again. Hard cancellation closes the session.

Preview and export share the frame API and get decoder modes from local and timeline settings respectively. Each asset chooses its own backend.

| Mode | Frame behavior |
| --- | --- |
| Automatic | Try hardware. Hardware initialization, format negotiation or readback failures before first delivery fall back to CPU for this asset. Report subsequent errors directly |
| CPU | FFmpeg software decoding. libvpx reads separate alpha data for transparency-tagged WebM |
| GPU | Require real hardware frames and successful readback. Report asset path and backend when source bit depth, chroma sampling or alpha cannot be preserved |

macOS uses VideoToolbox and verifies the system hardware acceleration property. Windows prefers D3D11VA. Extended chroma or high-bit-depth HEVC and ProRes 4444/XQ can use Vulkan. Actual support depends on hardware, driver and source format. `VideoSource.Backend` reports the actual backend after successful sampling. Read `FallbackReason` after automatic fallback.

The decoder treats video stream start as zero. The mixer applies the relative audio stream offset once. Video rotates in 90° increments by display matrix and converts by color tags and range to sRGB BGRA8888, preserving straight alpha. Unsupported bit depths, display angles or auxiliary color metadata produce explicit errors.

## Media import settings

Select one source or multiple sources of the same type in Project. In the Inspector, **Apply** saves the changes and starts importing. **Revert** discards the draft. **Reimport** rebuilds derived data with the saved settings. For mixed selections, only the fields you edit change. The project keeps each source file and its GUID.

| Source | Controls and effects |
| --- | --- |
| Image | A maximum size of zero keeps all pixels. A positive limit caps the longest edge for preview and final rendering while preserving layout size and alpha bounds. Select high-quality, linear or nearest-neighbor sampling. Mipmaps supply smaller levels for reduced-size drawing. Compact mode stores compressed WebP preview levels. Paused frames and export use lossless levels. Alpha defaults to the decoder interpretation. Override it for premultiplied or opaque input, or repair colored fringes on partially transparent edges. |
| Audio | Choose stereo, mono, left or right. A single channel feeds both speakers. Peak normalization precedes gain in dB. High-quality resampling uses a longer filter when converting native samples to 48 kHz. Preload prepares analysis and mixing PCM during import. Otherwise the first consumer prepares what it needs. Processed sources always go through the mixer for export. |
| Video | Sound is on by default and uses the same PCM preload policy. Enable a proxy to store independently decodable WebP frames at a chosen short-edge resolution and quality from 1 to 100. The index keeps source frame intervals, rotation and alpha. Reduced-resolution playback and dragging can read the proxy. Full-resolution preview, still frames, frame stepping and export read the original. The timeline can still present that frame at 1/2 or 1/4. A missing or damaged proxy falls back to the original. |
| MIDI | In the Inspector, track and channel numbers start at one. Zero selects all. Transpose in semitones and multiply velocity. The generated `.nvasset` event score retains source track identities, channels, markers, tempo and meter changes. Extract a separate score to edit it. A plain `.json` file is text. |

The project stores thumbnails, BGRA pixels, proxy frames and score data in `Caches/Imports/`, keyed by source content, relevant settings and format version. Queued exports share the project cache and select entries using their own frozen inputs. Closing the project and removing derived files frees space. Rebuilding long video proxies can take time.

## Timeline mixing

`AudioMix` mixes audible clips to 48 kHz stereo float PCM. Clip bounds, source in point, speed, gain, fades and volume curves determine output. Clip curves use local time. Track and ancestor group curves use absolute timeline time. Mute and solo change the mix. Gaps use silence. Each channel is limited after summation.

Place song-length falling notes or spectrum effects on a separate visual track and bind MIDI or audio tracks respectively. Analysis samples bound clips at mapped source times independently of mix volume, mute and solo. Changing transitions on other visual tracks preserves sample positions. Moving or trimming a sampled source changes corresponding reads.

## Analysis

`AudioSource.LoadAsync(path, token)` selects the first audio stream and caches 48 kHz mono 32-bit float samples temporarily. Total downmix gain is capped at 1 to avoid amplification of identical channels. Cache size is about 11.52 MB per minute. Call `Dispose()` when both preview and export finish using the source to release handles and remove temporary data.

- `Analyze(seconds, bands)` reads 2048 samples centered at the given position, about 42.67 ms. Positions outside media return silence. Windows overlapping either end use zero padding. Separate threads read by file offset independently for simultaneous preview seeking and frame export.
- `Energy` is linear RMS. Each of the other three arrays contains `bands` elements. `Spectrum` uses a Hann window, FFT and logarithmic band peaks. `Waveform` takes each segment's signed center sample and `Envelope` its absolute peak.
- `GetWaveform(points, token)` scans the cache from the start for a whole-track absolute peak overview. Generate once in the background for long files and reuse in the UI.

## Dual-window spectrum

Connecting the Dual-Window Spectrum node makes preview and export wait for whole-track analysis. On first open, the workbench shows cache check, stereo decoding, spectrum calculation, whole-track normalization and cache saving in sequence. The percentage counts frames with completed dual-window transforms only. Projects with C# drawing nodes also show first-frame preparation in Preview.

`DualWindowSpectrum` queries native sample rate through `ffprobe` and reads stereo at that rate via the native decoder. Adjacent frames share a sample block. Rational frame rate positions each frame's 8192- and 2048-point Hann windows. macOS prefers Accelerate double-precision complex transforms. Other platforms or native plan failures use managed FFT. Both combine left and right channel power, normalize by each band's 99.6th percentile over the track and calculate envelopes in chronological order.

Native decoding uses v3 PCM keys and v2 spectrum keys. Audio processing settings are part of the content identity. Older results regenerate on next analysis. `Caches/Audio/` separately stores mono analysis data and stereo mix sources, reusable across clips of the same asset. Complete dual-window results go in `Caches/Spectrum/` keyed by content, frame rate and algorithm version. Hits are verified before reading. Cancelling leaves no usable partial result. Changed audio, rate or failed verification triggers recalculation.

## Playback clock

`AudioPlayer.Play(mix, seconds, endSeconds)` plays from an absolute timeline position to the specified end. Preview calls `AudioMix.Read` in blocks. [Export](export.md) uses `AudioMix.WriteAsync` with identical sampling and mixing. Without audible clips a monotonic clock drives the picture. Source audition reuses stereo PCM for preloaded or processed audio. An unprocessed source with preloading off streams directly through the audio player.

With audio, C# prepares PCM in background blocks of up to 4096 frames. System output queues up to 12000 frames, 250 ms at 48 kHz. macOS uses CoreAudio and Windows uses WASAPI. `PositionSeconds` counts media sample frames played by the device. Queued frames and silence inserted for underruns never advance timeline time.

`AudioPlayer.Volume` sets the gain of this output stream from 0 to 1, including audio already queued. Preview mute sets the output gain to zero while keeping the chosen volume in the window. The same device clock advances through mute. The player restores the gain before starting a new queue. Analysis and export still read the original mix.

Pause saves the played position and releases the device queue. Resume or seek creates a new queue at the target. `IsPlaying` becomes false after draining. Device switches or clock errors stop playback and expose `Error`. `Stop()` clears the source and resets position. Release the player on project closure.

## Verification

Run these tests after the corresponding Release build at the repository root.

```sh
dotnet test tests/NanoVideo.Media.Tests -c Release
dotnet test tests/NanoVideo.Export.Tests -c Release --filter FullyQualifiedName~AudioMixExportTests
```

Regular tests generate WAV, FLAC, variable-rate video, 10-bit HEVC and transparent media. A controlled device tests unplayed queues, disconnects, seeking and draining. Enable additional hardware checks with these variables.

| Variable | Check |
| --- | --- |
| `NANOVIDEO_TEST_AUDIO_DEVICE=1` | Play zero samples on the default device and check advancing clock, pause, resume, seek and stop |
| `NANOVIDEO_TEST_VIDEOTOOLBOX=1` | Require actual VideoToolbox hardware frames for H.264 and 10-bit HEVC on Mac |
| `NANOVIDEO_TEST_D3D11VA=1` | Require actual D3D11VA hardware frames for H.264 on Windows |
| `NANOVIDEO_TEST_VULKAN=1` | Require actual Vulkan decoding with preserved alpha for ProRes 4444 on capable Windows devices |
| `NANOVIDEO_SPECTRUM_AUDIO` and `NANOVIDEO_SPECTRUM_FEATURES` | Compare whole-track dual-window analysis with local audio and reference features |

## Code origins

Video sessions, color parsing, hardware readback, audio decoding and system audio device code were ported from [AegiNext native](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/tree/dc09609d4965f10d496a780c859d26b3b7b3d2c0/native) under GPLv3. Each port records original relative path and commit. NanoVideo adapts the independent C ABI, version checks, rotation, straight alpha, relative audio timing and channel mixing using this repository's CMake targets and SDK. Building requires no AegiNext source directory.

## Timeline audio analysis cache

Project `Caches/Audio/` stores decoded PCM and `Caches/TimelineAudio/` stores waveform and spectrum data by content and decoder configuration. After preview pipeline readiness, the timeline automatically prepares waveforms for clips with audio. Spectra generate when first selecting a spectrum mode. First decode prepares complete stereo PCM. Later work prioritizes visible ranges and fills other areas in the background. Identical content is shared across clips, timelines and windows in one project.

- Waveforms store combined minima and maxima every 256 frames on a 48 kHz stereo grid. Zooming reads local PCM directly, transitioning from an envelope to two sample curves.
- Spectra compute a column every 256 frames, about 5.33 ms. Low, middle and high frequencies use 8192-, 2048- and 1024-point Hann windows, blending power near 500 Hz and 3 kHz. Combining channel power preserves opposite-phase content. The 256 logarithmic rows cover 20 Hz–20 kHz with brightness from −96 to 0 dB. Column spacing differs from analysis window width.
- Each block covers up to 262144 sample frames, about 5.46 seconds. Every four columns combine into another level to preserve transient peaks when zoomed out. Each cache has algorithm-version directories and blocks containing indices and checksums. Both analyses together use about 238 MB per hour plus 1.38 GB stereo float PCM, depending on filesystem and existing caches.

Cancellation preserves completed blocks. A red dashed line indicates failure or cancellation. Retry audio analysis from the track header. Damaged blocks rebuild on read. After closing, remove `Caches/TimelineAudio/` separately to free space. It rebuilds on demand. Preserve original media. The dual-window spectrum effect independently uses `Caches/Spectrum/`.
