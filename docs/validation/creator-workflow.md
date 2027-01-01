# Authoring workflow verification

English · [简体中文](creator-workflow.zh-CN.md)

This run started with the standard and programmable versions of [Night Voyage](../creator-workflow.md) and covered media previews, editing, text, animation, scripts and delivery. The Release environment used an Apple M5 Max, macOS 27.3 arm64 and .NET SDK 10.0.404.

## Build and interaction

```sh
pwsh -NoProfile -File ./build-native.ps1 -Configuration Release
dotnet restore NanoVideo.sln
dotnet build NanoVideo.sln -c Release --no-restore -m:3 -nr:false
NANOVIDEO_TEST_AUDIO_DEVICE=1 NANOVIDEO_TEST_METAL=1 NANOVIDEO_TEST_1080P=1 \
  NANOVIDEO_TEST_VIDEOTOOLBOX=1 dotnet test NanoVideo.sln -c Release --no-build -m:3 -nr:false
```

The Release build passed with 0 warnings and 0 errors. Native CTest passed 5 cases. Across 10 managed test projects, 1,197 cases passed with 0 failures and 0 skips. Conditional CoreAudio, Metal, 1080p and VideoToolbox tests were enabled.

The full-length comparison additionally set `NANOVIDEO_SPECTRUM_AUDIO` and `NANOVIDEO_SPECTRUM_FEATURES`. The tide and rain test signals from Night Voyage occupied the left and right channels respectively, with silence from 10 to 10.5 seconds, producing a 24-second, 48 kHz, 16-bit stereo WAV. An independent local C++ program generated the reference table with the two-window algorithm, transforming each channel in double precision and writing 96 bands and 4 envelopes per frame as little-endian float32 at 60 fps. The test checked 144,000 values across 1,440 frames individually. RMS error was `2.64e-8` and maximum error `1.19e-7`. This comparison used synthetic signals. No external original song or reference data was involved. The test skips without the two variables.

| Scenario | Verification |
| --- | --- |
| Project | Copying included audio by default. Same-volume APFS results appear below. Cross-volume transfers fell back to ordinary copies. Project and composition history were tested separately. Redoing placement did not create another media asset. |
| File menu | From a texture in search results, navigation opened the Draw script referencing it and returned to dependencies. Deleting an item or undoing an import preserved files still referenced. Checking script references did not execute user code. |
| Sources and editing | The test checked variable-frame-rate source time per frame and audio ranges at 48 kHz sample boundaries. Video, images, waveforms, spectra and MIDI used independent source positions. After a synchronized insert, the shifted title continued to read animation to the right of the cut, starting at 60°. Failing to preserve an old reference cancelled the entire edit. |
| Text and properties | Checks covered single characters, paragraphs, multiple clips and shared styles separately. Mixed formats showed a dash and arrow keys controlled the nine-point anchor. A manual 80% value produced 106% and 108% with different driver orders and returned to 80% with drivers off. |
| Components, tools and IDE | Checks covered preview fallback to the previous version on error, safe mode, script diagnostics and line/column navigation. A separate VS Code instance reported matching cursor positions at line 22, column 13 of `Pulse.cs` and line 6, column 8 of `星光.hlsl`. Batch generation of 12 chapter titles covered cancellation, confirmation, undo and redo. |
| Composition and export | Checks covered instance isolation, three-way variant merges, cancelling review, nested dependencies, missing unretained media, and changes to sources and destinations after queuing. Dependencies were checked per output work, allowing unrelated works to export. |

Native checks used separate windows. The [UI test project](../../tests/NanoVideo.Desktop.Ui.tests/NanoVideo.Desktop.Ui.Tests.csproj) built with `-p:NanoVideoNativeCheck=true` ran [NativeWorkbenchProbe](../../tests/NanoVideo.Desktop.Ui.Tests/NativeWorkbenchProbe.cs) with `--native-example`, `--native-project`, `--native-components`, `--native-source`, `--native-inspector` and the default scenario. [NativeVariantProbe](../../tests/NanoVideo.Desktop.Ui.Tests/NativeVariantProbe.cs) built and ran with `-p:NanoVideoVariantProbe=true`. Each run's first argument was its screenshot output directory. Two rounds produced 154 screenshots each. The 12 crops of character formatting and nine-point anchors in three languages matched byte for byte. Checks covered Chinese, English and Japanese, context menus, docked and floating windows, pinned inspectors and variant comparisons. Source preview also tested mute and editing controls at a width of 240 logical pixels.

### File copying

On a single APFS volume, the application's `AssetCopy.Create` cloned an 8,388,625-byte sample in 1.33 ms. macOS `getattrlist` queried `ATTR_CMNEXT_CLONEID`, `ATTR_CMNEXT_CLONE_REFCNT` and `ATTR_CMNEXT_PRIVATESIZE`. Before cloning, the source reported 8,392,704 exclusive bytes. After cloning, both files shared a clone ID and had 2 full clone references and 0 exclusive bytes each. Changing one byte at offset 131,072 in the copy and flushing to disk gave the files different clone IDs and 16,384 exclusive bytes each. The original passed a byte-for-byte comparison. These values exclude filesystem metadata and depend on the volume and write method.

Copying from the work volume to the temporary volume used an ordinary copy. The destination matched the original. Cancellation and an existing file of the same name left no partial file and preserved the destination. These measurements cannot predict space savings on other filesystems.

After duplicating the “Letter from the Tide” folder in the project panel, the test saved and reopened the standard and programmable versions. Both works retained their own titles. The copy used a new intro, named ranges, media, components and materials. Duplicating a composition and audio together transferred corrected beats to the new audio while the unselected intro stayed shared. The programmable version compiled the originals and copies together, yielding two components and two editor tools. Copying scripts and styles changed only recognized resource references in the copies. Original script bytes on disk stayed identical.

A separate temporary project duplicated a drawing script that depended on a shared helper class. Selecting the script alone kept its original bindings. Including the helper and style switched it to the new resources. After saving, reopening and removing the original drawing script, compilation passed for both the frozen copy and a node group inserted across projects. Unrelated files in the helper's namespace stayed out of the package.

## Playback and scrubbing in a native window

```sh
ui=tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -p:NanoVideoPlaybackProbe=true
probe="$ui/bin/PlaybackProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll"
dotnet "$probe" --quality-check
dotnet "$probe" --export
dotnet "$probe" --export
```

The [probe](../../tests/NanoVideo.Desktop.Ui.Tests/PlaybackProbe.cs) created a 32-second, 1920 × 1080, 60 fps project. A C# component rotated the foreground, single-pass HLSL drew the background and CoreAudio played zero-valued PCM. The window measured 1512 × 920 logical pixels at 2× scale using Metal and GPU shaders. Sampling covered 30 seconds starting at second 1. Cold and warm refer to the first open and a reopen in the same process, with 37 scrubs each time. Automatic quality remained full throughout. Generated layers requested no video proxies.

Each distinct target frame counted once after Skia drawing and GPU synchronization. It counted as on time only when the audio clock fell within that frame's interval at completion. The measurement includes workbench drawing and excludes physical scanout and speaker latency. Scrub time starts at release and ends when the full-size target frame finishes. The performance retest used `0aed4e7`. Later changes protected output paths, clip references and project dependencies.

| Scenario | First frame, ms | Scrub P50 / P95, ms | Completed / on time, target 1,800 | Audio clock minus frame start P95, ms | Full export, s |
| --- | ---: | ---: | ---: | ---: | ---: |
| Warm before scheduling change | 192.59 | 19.94 / 20.46 | 1,734 / 29 | 38.65 | 8.57 |
| First cold start | 882.24 | 19.90 / 28.95 | 1,800 / 1,799 | 13.10 | 8.74 |
| First warm start | 192.46 | 19.90 / 20.59 | 1,800 / 1,800 | 12.23 | 8.49 |
| Second cold start | 853.54 | 19.98 / 24.24 | 1,800 / 1,800 | 13.10 | 8.66 |
| Second warm start | 199.88 | 19.92 / 20.65 | 1,799 / 1,797 | 12.42 | 8.56 |

Both warm runs met the targets of at least 1,782 on-time frames and scrub P95 at most 150 ms. Script round-trip P95 was 0.258 and 0.350 ms. Shader upload, rendering and copy P95 was 2.646 and 2.666 ms. Five additional 1080p readbacks gave P95 of 3.309 and 3.078 ms. The desktop process working set sampled every 100 ms peaked at 482 and 471 MiB warm. A separate 3-second run verified half- and quarter-size previews, CPU shader fallback and restoration of full quality on pause.

### Cache and quality

- The 1080p30 Night Voyage case fetched 20 frames from 0.4 seconds. Full-size first reads took 354 and 355 ms over two runs. With both dimensions halved, the first 20 frames took 405 to 425 ms. Quarter size took 381 ms. After five repeats per size, all 100 reduced-size queries in each run hit the cache and fetching 20 frames took 0.003 to 0.194 ms. This measured only `SourcePlayer.GetFrameAsync`. Generating the first thumbnails adds overhead. Replaying the same range benefits from reuse.
- Offscreen tests measured 20 frames each. Single-pass 1080p at one quarter of each dimension reached P50 / P95 of 7.43 / 7.55 ms. Three-pass 4K forced to full quality reached 19.59 / 21.47 ms, exceeding the 16.67 ms frame budget for 60 fps.
- Both projects exported 6 CPU H.264 frames before and after preview. Within each project, full-size frames matched and decoded comparisons found zero differences over 62,208,000 pixels with zero source time error. Comparing decoded middle frames with the corresponding uncompressed images yielded mean absolute error per channel of 14.34 and 7.42, including limited-range BT.709, chroma subsampling, lossy compression and color conversion.

Separate tests imported personal templates and node groups with textures, styles and materials used only by Draw. They removed the temporary original project and library entry before reopening. In the rendering case, the template copy's center pixel matched the original. Decoding H.264 encoded by an independent worker verified color channel order.

## Standalone application and final videos

`pwsh -NoProfile -File ./scripts/publish.ps1` generated a macOS arm64 application and ZIP. The package was extracted into a separate directory for `codesign --verify --deep --strict` and checks of licenses, native libraries and the export worker. Two previously unopened examples were also unpacked to paths containing Chinese characters and spaces. All 95 files were checked. Running `--script-project` on the programmable version produced a solution that compiled. Export without permission failed without writing a video.

The packaged application exported the standard Night Voyage and Before the Rain Stops, selected the retained portrait version through `--version` and explicitly passed `--trust-code` for the programmable version. All four outputs ran 24 seconds at 30 fps, each containing 720 H.264 frames and 1,125 frames of 48 kHz AAC. Landscape measured 1920 × 1080 and portrait 1080 × 1920. `ffprobe` verified the names and start and end times of all 12 chapters. SHA-256 hashes of decoded audio and video matched corresponding development-build exports.

In a temporary directory, `pwsh -NoProfile -File ./tests/Build/Build.Tests.ps1` verified platform, SDK, versions, dependency merging, digest validation and compilation of a test NSIS installer.

Windows x64 filesystem behavior, installer, WASAPI, graphics hardware and export still needed physical-machine checks. External IDE line and column navigation was not tested in a real Rider window. The macOS development package used local ad hoc signing without Developer ID signing or Apple notarization.
