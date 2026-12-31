# Video export

English · [简体中文](export.zh-CN.md)

Open File → Export Video or use the timeline export button. Current timelines and retained versions start from their own canvas, frame rate and range. The left preview shows the playhead frame or the first range frame when outside. Configure this output on the right and choose a destination and start export below. Editing or cancelling leaves the timeline and retained version unchanged. The [command line](../README.md) and MCP use MP4 defaults.

## Picture and duration

- Match the timeline or start from landscape 720p, 1080p or 2160p, portrait 1080 × 1920 or transparent ProRes. Enter a percentage to scale both dimensions. With aspect locked, changing either updates the other, rounded to the nearest positive even integer. Unlock to set them independently.
- When aspect changes, Fit preserves the composition with padding, Fill crops centrally and Stretch scales axes independently. Timeline coordinates and nested design sizes stay unchanged.
- Enter an integer frame rate or a fraction such as `30000/1001`. Exporting ten seconds of 24 fps at 60 fps evaluates animation and effects on the new clock and selects video frames by media time. The result has 600 frames and ten seconds of audio. A partial interval still gets its last frame.
- Choose the [timeline range](timelines.md), the full timeline or temporary in and out points. Full length ends at the last visible picture or audible audio clip. MIDI and markers do not extend it. Without audible audio or with No Audio, output includes video and optional chapters only.
- Audio is trimmed once at the in point and padded with silence if shorter than picture. Only named chapter markers are included. When a range starts mid-chapter, the current chapter starts at output time zero and subsequent chapters subtract the in point. Audio and chapters retain timeline timing even if animation restarts at zero.

## Codec settings

| Video | Containers | Software encoder | Optional hardware |
| --- | --- | --- | --- |
| H.264, HEVC | MP4, MKV | libx264, libx265 | macOS VideoToolbox, Windows NVENC, QSV, AMF |
| VP8 | MKV, WebM | libvpx | None |
| VP9 | MKV, WebM, MP4 | libvpx-vp9 | Windows QSV |
| AV1 | MKV, WebM, MP4 | libsvtav1 | Windows NVENC, QSV, AMF |
| ProRes 4444, 4444 XQ | MOV | prores_ks | None |

**ProRes 4444** and **4444 XQ** enable **RGB + Alpha** by default. Checkerboard areas indicate transparency. Output preserves layer alpha and transparent padding. Hide opaque backgrounds for transparent titles. Ordinary RGB uses timeline background and black padding. Compositing uses 8-bit premultiplied BGRA. Transparent output converts back to straight RGB before encoding 4:4:4 with 16-bit alpha. Higher encoding precision cannot recover additional source color precision.

Other codecs offer speed and rate control. Automatic uses encoder defaults. Quality mode uses software, CQ with target bitrate for VP8 and CRF otherwise. Smaller values give higher quality. VBR and CBR target 0.1–200 Mbps. Speed presets map to the actual encoder. Audio is optional. MP4 and MKV support AAC or Opus, WebM uses Opus and MOV supports 48 kHz stereo PCM or AAC. AAC and Opus accept 32–512 kbps.

Preview decoding follows local preferences. Export takes `DecodeMode` and `EncodeMode` defaults from the timeline, initially Automatic. For older data explicit `PreferHardware=false` maps to CPU encoding and `true` to Automatic. New fields take precedence.

| Mode | Source decoding | Composite encoding |
| --- | --- | --- |
| Automatic | Try hardware per asset with fallback for hardware failure before delivery of the first frame | Initialize hardware at target dimensions and rate, falling back to software when all candidates fail |
| CPU | Software only | Software encoder listed above |
| GPU | Require hardware for videos needing decoding | Hardware only, reporting candidate backends and failure reasons |

Support depends on OS, device and driver. Generator-only projects need no video decoder session and can still use GPU encoding. Frame writes, disk or muxing failures after initialization stop export. `VideoExportOptions.EncoderSelected` reports the selected encoder and failures of preceding candidates.

## Retain reproducible output

File → Output Versions checks the current production and referenced compositions only. Right-click a composition in Project to manage its versions. Retain Current Version saves the design and required files before delivery. Check which version will be replaced before updating. Successful export of a production containing variants also updates its retained version.

- Versions keep actual dependencies and reuse content already retained by digest.
- Compare and update conflicting variants, or choose Export Retained Version under Output Versions to deliver a verified version. Unrelated productions can still export. Versions omit script authorization. Preview fallback to older scripts never substitutes for export checks.
- Move `versions/` with the whole project. It also stores variant baselines and local changes. Clean up unreferenced content only through Output Versions.
- For Draw scripts selecting assets at runtime, list possible dependencies using [resource declarations](materials-and-styles.md#graphs-and-scripts).

For CLI export of the same production, use Copy Full Version ID. This example assumes `VERSION_ID` in the shell. Add `--trust-code` for the programmable edition after review.

```sh
NanoVideo.Desktop --export "夜航/Assets/潮汐来信/夜航 · 竖屏.nvtimeline" "夜航-确认版.mp4" --version "$VERSION_ID"
```

## Render an imported effect

After importing an [asset package](asset-packages.md), check each instance's inputs, fonts and script trust in the target production. Referenced components, nested effects, materials, shaders and textures become part of the production's output version. For a text or image override on a single composition instance, inspect the production that ultimately uses it.

Each queued job uses its own frozen content. To deliver two texture or script versions, queue one, edit the asset and queue another to a different file. Retain versions for future delivery. Versions do not inherit permission to execute scripts. Desktop preview scaling such as 1/2 or 1/4 leaves output dimensions unchanged.

## Protect existing output while queued

On destination selection NanoVideo records the resolved directory, file existence, size, creation time and last modification time. Overwrite confirmation applies only to that file. A new file, a moved or modified original or a parent link resolving to a different directory stops the job. Inspect the directory and reselect the file. Direct output to symlinks is prohibited.

These checks rely on filesystem metadata without reading the entire old video. Rewrites with identical size and timestamps may go undetected. Use different filenames for simultaneous deliveries.

## Inspect one frame or the full video through local MCP

Specify project session, revision and timeline in [MCP](mcp.md). For `render_frame`, `frame` starts at 0 on the export range's first frame. `export_video` accepts job-specific encoder and decoder options. Both require new absolute output paths and produce PNG or MP4 at original production dimensions. For historical delivery call `list_output_versions` first and supply the full `versionId`.

After submission use `get_job` to check frozen version, frame count, dimensions, actual encoder backend and warnings. Later edits or preview quality changes leave frozen content intact. Check final job status after project closure, trust revocation or another application creating the target first. If publication succeeds but version retention fails, results include the output path and a warning. See [Tool calls and recovery](mcp-tools.md).

## Export process and frame order

1. Before desktop queueing or CLI export, freeze the current design and dependencies or open the designated retained version. The main process checks source and destination state and sends a snapshot and authorization for this run to `NanoVideo.Export.Worker`. CLI export with user code still requires `--trust-code`.
2. The worker shares `NanoVideo.Pipeline` with preview and renders premultiplied BGRA to an offscreen Skia canvas. Without script processes, HLSL effects or video decoders it can render concurrently. Parallelism uses the smaller of half the processor count and the number of complete frames fitting in 1/32 of available memory, clamped to 1–6. Other jobs render one frame at a time.
3. `OrderedFrames` bounds in-flight frames. Buffers become reusable after synchronous writes complete. Native code receives zero-based frame numbers in order, stride and complete pixels, derives timestamps from rational frame rate and converts to limited-range BT.709 4:2:0 or ProRes 4:4:4 according to encoder. Compressed packets are staged in `video.nut`.
4. The native muxer interleaves compressed video, optional audio and chapters in the chosen container. Video is encoded once. MP4 uses `hvc1` for HEVC. Native code validates muxed packets and timestamps. Bundled `ffprobe` decodes the first frame and checks streams, dimensions, color, start, frame rate and chapters, plus frame count and audio duration in MP4 and MOV. The worker returns temporary output details only.
5. After a matching success result and normal worker exit, the parent rechecks destination and assets. Only a verified, uncancelled job moves the temporary file to its final path and reports 100%. Overwrite is refused by default. Cancellation or failure cleans up the job's temporary directory and associated processes.

Stateful projects evaluate in order. When the same byte budget permits two buffers, the worker renders frame N + 1 while the encoder writes frame N. Smaller budgets use one buffer. A private frame may include 16 readable padding bytes to avoid a native staging copy. External writers still require exactly the BGRA payload. The worker keeps the isolated feedback surface for consistent blending and releases borrowed source frames after drawing. Nested timelines and scaled output retain their original transforms. Canceling or failing a write stops production and waits for outstanding work before disposing of the session.

For opaque output at the original dimensions, a stateful composition without video decoders or shader feedback can record drawing commands in frame order. Scripts and particle simulations finish before recording the next frame. Up to four completed recordings can rasterize independently into separate buffers. The encoder consumes each frame in order. The worker reserves space for the encoder and accounts for two input images per recording when sizing the queue. With fewer than two available slots it draws directly. Alpha export, scaling, video and feedback use the direct path for stateful compositions.

For measurements set `NANOVIDEO_EXPORT_PROFILE` to an existing absolute directory. Each successful video job writes one JSON file with stage times, frame counts, transfer volumes and peak worker memory. Parallel stages overlap. For controlled comparisons only, set `NANOVIDEO_EXPORT_SERIAL=1` to disable encoder overlap in stateful projects, `NANOVIDEO_EXPORT_TIGHT=1` to remove padding, `NANOVIDEO_EXPORT_DIRECT=1` to bypass recorded rasterization or `NANOVIDEO_EXPORT_DEFERRED=1` to use delayed drawing. These switches require profiling. They do not change the selected codec or its quality settings.

## Audio and chapters

- `CopyCompatibleAudio` defaults on. A single complete unprocessed source track must pass MP4/M4A, AAC, start and duration checks. `ffmpeg` trial-muxes one packet. On success the native muxer reads the first AAC track directly, retaining preroll, data and timestamps. One decoded packet of trailing sample padding is allowed. Opus in Ogg may also remux directly to WebM, MKV or MP4 after start, preroll sample and duration checks.
- Otherwise the worker uses preview's `AudioMix` for trimmed 48 kHz stereo float PCM with mute, solo, volume curves and fades. Bundled `ffmpeg` pads the end and creates the chosen track. Copy-if-compatible mode defaults to AAC on transcode, or Opus for WebM.
- Chapter times round to milliseconds and must increase strictly. Adjacent chapters cannot share a millisecond. Titles support Chinese, line breaks and metadata special characters. If the first chapter starts after zero, MP4's Nero chapter table preserves the start while QuickTime chapter track readers may display it from zero.
- Temporary and final files share a volume. Reserve space for compressed video, temporary output, optional PCM and compressed audio. Stereo 48 kHz float PCM needs about 23 MB per minute.

## Verification

Prepare native libraries from the repository root using the [build instructions](../README.md), then run export regressions.

```sh
dotnet test Tests/NanoVideo.Export.Tests -c Release
```

On a Mac with VideoToolbox, require actual use of both hardware encoders and verify 600 frames at 1080p60 plus export of a project with audio.

```sh
NANOVIDEO_TEST_VIDEOTOOLBOX=1 NANOVIDEO_TEST_1080P=1 \
dotnet test Tests/NanoVideo.Export.Tests -c Release --logger 'console;verbosity=detailed'
```

Tests cover 44.1 and 48 kHz stereo, fractional frame rates, AAC packets and timestamps, chapter titles, decoding, progress, cancellation, render failure and overwrite protection. Simple shape write times do not measure node evaluation or lighting costs in real projects.
