# Component inspector and playback verification

English · [简体中文](component-inspector-playback.zh-CN.md)

This page preserves the baseline from the component refactor. See [rendering pipeline verification](gpu-playback.md) for later work on Metal precompositing, cache settings and long 4K runs.

The Release run on 2026-12-30 used an Apple M5 Max, 128 GiB, macOS 27.3 arm64 and .NET SDK 10.0.404. The workbench used Avalonia and Skia Metal, HLSL ran through Vulkan / MoltenVK and 4K video used VideoToolbox. The project format stayed at v1.

## Workbench and components

- The [component model](../components.md) addresses fields by host, component instance and field key. The workbench, script drag and drop and [MCP](../mcp-tools.md) share the same rules for checking hosts, dependencies and locks. Tests covered standard and group tracks, failed additions, restoration, reordering and migration from the earlier layout.
- The tests compile the [Inspector API](../inspector-api.md) examples. Regressions cover explicit overrides, derived types, drawer conflicts, read-only composite fields, list order, revoking script permission, failed hot reloads and reopening broken drafts. The native workbench uses the same field drawers to edit built-in transforms and project scripts. Built-in renderers and specialized text, shape, graph and material interfaces retain their individual capabilities.
- The inspector follows selection. Each component has a rounded, color-coded card. Pinned windows collapse independently. Native windows were checked in Chinese, English and Japanese, including the Add menu, asset preview and picker, pinned inspector and title bar. The center offset across 17 macOS window-button measurements stayed within 0.5 pt. Windows native windows and switching between monitors with different scale factors still required hardware checks.
- In native Shader Graph and VFX Graph windows, selection moved from a node to a project file and back to the same node. Automated tests checked pinned windows, isolated edits to nodes sharing an ID in graph copies, texture sources, port connections, function signatures, individual vector axes, simulation parameters, undo, save and reopen. A fixed layer input requires explicit conversion to a texture property. An externally renamed material uses the existing mismatch recovery action.
- The native workbench assigned values through project tree drag data and field Drop events. Once thumbnails loaded, the test checked that Shader Graph's compiled material texture and VFX Graph's evaluated particle texture matched the dropped asset IDs. Mouse events verified opening a preset node from a read-only asset card and returning to the card. Cross-process dragging from Finder was outside this run.
- The title's “…” menu offers Copy to Project and Edit for presets, material and precomposition actions, and custom form switching. A native window check compared menus for read-only presets and editable nodes. Headless tests invoked an old menu after switching objects, collapsing components and pinning windows to check that commands could not write to another instance. Add Component remained permanently accessible.
- `LayoutSize` edits width and height. `LayerBox` continues to store dimensions and fitting. Two- and three-dimensional vectors share keyframe times while each axis has its own tangents and curve. Tests covered scripts, graph ports, MCP, edits, undo, saving, reopening and export. The three-axis tests covered data. The build had no 3D scene or camera. A native window check confirmed pixel changes after dragging position to preview and restoration of values, document, pipeline and pixels on loss of pointer capture.

The same project with a three-pass 4K material, C# animation and a silent audio track ran 20 selections per inspector state and a separate 8 seconds of playback. P95 is the time from selection to completed layout in milliseconds. The last two columns show separate runs of 480 frames each.

| State | Repeated selection of same object, before | Two runs after | On time, run 1 | On time, run 2 |
| --- | ---: | ---: | ---: | ---: |
| Closed | 0.035 | 0.075–0.289 | 477 | 480 |
| All collapsed | 9.815 | 0.032–0.039 | 479 | 480 |
| Script expanded | 40.455 | 0.028–0.039 | 480 | 479 |
| Two pinned windows | 68.758 | 0.027–0.029 | 480 | 480 |

With the script expanded and windows pinned, P95 from first selection to visible custom fields was 49.97–65.50 ms. P95 from dragging a vector component to updating the image was 21.04–27.56 ms. During steady playback every state recorded 0 additional inspector script calls, page rebuilds or new cards. Rendering scripts followed their normal lifecycle.

## Test case and image quality

A reviewed local project was copied separately for the baseline, component refactor and stress test, preserving source media, duration and prior edits. The project, media, permissions and frame records remained local. Two 1080p60 timelines had 5 and 11 tracks. Existing node algorithms stayed in their graphs. A total of 8 layers received attachable intensity components and 3 of those also used animation rate. Default values preserved the previous image.

`LocalCaseTests` verified track and clip IDs, types, timing, source in-points, speed and the soundtrack source in a temporary copy. The 21 distinct sampling times covered the start, 8 seconds, 40 seconds, the middle of text, points before, during and after 4 transitions, and the last frame. Tests scrubbed back to previously sampled positions, compared the original, refactor and recorded preview pixel by pixel, and compared corresponding 2,048-frame stereo windows sample by sample. Both timelines underwent parameter changes, saving, reopening, difference detection and restoration. Each then exported 6 frames separately and decoded them to check dimensions. The full videos were not encoded.

`--quality-check` compared full-resolution images before and after a scaling request and the decoded output of two CPU H.264 exports within the same version. A total of 6 frames each of single-pass 1080p and three-pass 4K covered 12,441,600 and 49,766,400 pixels respectively. Both had 0 differences and 0 source time error. A 1/4 request actually rasterized at 1/4 in the single-pass case. The three-pass material retained its native size. Additional checks used odd canvas dimensions, transparent textures, fractional translations and rotations to verify rasterization in rows. Rotated layers must draw in full to preserve coverage along diagonal edges.

## Performance investigation

The baseline used `8ab47ab` with an adapted test window entry point. During warm 1080p60 playback, median material time was 0.606 ms at half quality and 1.535 ms at full quality. Of 1,800 half-quality frames, 13 were undrawn, 29 early, 34 late and 1,724 on time. All 1,800 full-quality frames were on time. At half quality, median time from submission to GPU completion was 26.48 ms. The earlier build chose frames by predicted presentation time. Coalesced UI submissions, composition callbacks and variation in actual completion all affect results. A single comparison cannot attribute all deviation to scaling.

A warm 1/4 run on the same baseline yielded 1,776 frames on time, 8 undrawn, 7 early and 9 late. A 3-second comparison isolated the effect of waiting for synchronization. On first open at half quality, waiting for GPU completion produced 178 / 180 on time. Without the wait, 171 / 180 were on time and 4 remained undrawn. After reopening, the counts were 179 and 180 respectively. Missing draws were reproducible with the wait disabled, and timing ended at different points in the two modes.

The updated build prefetched up to three display intervals in the background, up to 50 ms ahead at the timeline rate or 100 ms ahead when capped. It selected frames at draw time using the audio clock, filled a short queue before starting playback and predicted cost from only the first draw of each frame. In the mean-only comparison, 7 frames arrived 0.02–0.19 ms early at half quality in a warm run. Accounting for mean absolute deviation of draw cost reduced early and late counts to 0 in a rerun at that setting. Continuous scrubbing coalesced inputs from the same iteration to avoid repeated script cancellations and worker restarts. Manual quality remained fixed and simplified rendering stayed off. Feedback and simulations advanced step by step during catch-up. Warm-up could skip only independent layers known to contribute nothing to current feedback. Adjustment layers, generators and graph dependencies retained their evaluation paths.

| Measurement | Result |
| --- | --- |
| Advancing 4K video by 6 frames | VideoToolbox 60.42 → 25.67 ms, CPU 51.84 → 18.93 ms. Timestamps and full-frame BGRA digests matched for 52 targets per backend. Differences in single-step playback were within run-to-run variation. |
| Independent particle layer | Skipping repeated serialization of the main layer and shortening simple draw commands reduced median offscreen preparation from 6.74 → 1.80 ms. |
| 15-track mixed 4K copy | Successive changes added command recording, parallel color conversion, reuse of nested images, parallel work for independent materials and scripts, buffer reuse and script batching. Median offscreen preparation measured about 158.4, 113.3, 47.1, 35.5, 15.0 and 11.66 ms respectively. The last run had P95 of 14.17 ms and a maximum of 16.81 ms. |

The offscreen measurements excluded the first 10 of 90 consecutive frames. After scrubbing back to frames 60, 61 and 89, the test rechecked pixels and compared them with a second pipeline without prefetch. In the final 15-track run, recovery took 262, 11 and 194 ms, replaying 59, 0 and 27 frames respectively. Two exceeded 150 ms. Background load varied across stages, so these timings served to locate bottlenecks. Actual window completion also includes upload, compositing, queuing and GPU synchronization.

## Native workbench

A frame counted as on time when it finished in the target audio-device interval. Only the first completion counted. Redraws added no frames. Misses include undrawn, early and late frames. Cold and warm refer to the first open and a reopen in the same window, sampled after one second of warm-up. The system reported two external 5K displays at 100 Hz plus the built-in display. At 2× scaling, the test viewport measured 1,790 × 832 physical pixels, while project and materials evaluated at their own target sizes. The test did not capture the window's display and actual refresh instant per frame. Synchronized GPU completion does not measure display scanout.

The 4K60 targets were at least 1,799 / 1,800 frames on time over 30 seconds and 35,964 / 36,000 over 10 minutes, at most one consecutive miss and no accumulating audiovisual drift. Sustained tests included no seeks. One long run overlapped other builds and tests. A three-pass material with C# achieved 34,996 / 36,000 on time with a longest streak of 35 misses. Each final scenario ran separately.

### 1080p60 and backward scrubbing

| Workbench scenario | Cold on time / 1,800 | Warm on time / 1,800 | Longest warm miss streak | Warm frame interval P95 | Warm P95 for 37 seeks |
| --- | ---: | ---: | ---: | ---: | ---: |
| Single-pass baseline, half | 1,800 | 1,798 | 1 | 22.18 ms | 24.64 ms |
| Single-pass baseline, full | 1,793 | 1,797 | 1 | 21.08 ms | 25.77 ms |
| Component case, full | 1,800 | 1,800 | 0 | 20.33 ms | No seeks |
| Component case, half | 1,788 | 1,800 | 0 | 20.41 ms | No seeks |

The previous build's warm half-quality seek P95 was 200.23 ms. The updated half-quality baseline had two isolated missing draws in the warm run, 1 frame short of the suggested 1,799. The component case rasterized at 0.5× for half quality. The real case still missed 7 consecutive frames once at half quality on first open.

### Frame caps, workers and video buffers

The viewer toolbar selected a cap on a 60 fps timeline. At 30 fps the samples were frames 0, 2 and 4. At 24 fps they were 0, 2, 5 and 7. Deadlines used display intervals. At 0.9875 seconds, seeking during 30 fps playback requested frame 58 and seeking while paused requested frame 59. Tests also covered switching rates during playback, returning to the original rate, replaying from the end and stepping frames during playback. A 60,000 / 1,001 fps unit test sampled source frame numbers and time windows over 10 hours. The selected rate is an upper bound.

When first capped at 30 fps, the mixed project still read neighboring video frames ahead. A 30-second warm run had median retrieval time of 24.01 ms for video frames actually used and met only 7 of 900 display windows. With the cap applied, target PTS now derives from the next display time, in-point and speed, with exceptions for multiple samples of one source and feedback. Prefetch starts after all layers finish retrieval to avoid moving a decoder still in use.

The short tests below cover two consecutive development stages. Each measured 3 seconds of visible intervals. Allocations are cumulative managed allocations in the process from requesting playback through stopping the timer, including queue preparation and warm-up. They differ from resident memory. Collections are changes in the highest-generation GC count.

| Warm full quality | On time before reuse | On time after reuse | Allocations, decimal MB | Highest-generation collections |
| --- | ---: | ---: | ---: | ---: |
| Three-pass 4K video, 60 fps | 79 / 180 | 180 / 180 | 6,945 → 113 | 21 → 1 |
| Mixed 4K, 30 fps | 74 / 90 | 90 / 90 | 4,427 → 241 | 61 → 0 |

A 3840 × 2160 BGRA image occupies 33,177,600 bytes. Previously each decode allocated a fresh array. Reuse now waits for the cache, recording tasks and Skia images to release their references. Public snapshots are excluded from reuse. Tests covered eviction while holding an old image, redrawing after pipeline disposal, variable-frame-rate sources, speed changes and reverse seeks.

The mixed project also enabled batching of adjacent independent components. A regression with nine stateless instances sent a single request and still executed each instance once. In the mixed case above, median total script round-trip time fell from 12.53 to 4.50 ms. Both changes contributed. History warm-up retained writes, `previous_*` reads and upstream dependencies. CPU and Metal tests reduced warm-up from 3 passes to 2 or 7 passes to 5. Regular display frames ran all passes. The automatic backend also retained full validation on its first frame.

Forward playback previously returned the first image with a PTS equal to the target. With two different images sharing a timestamp, this could disagree with backward seeking. An FFV1 fixture with 10 images and 5 distinct timestamps reproduced the BGRA difference. Only the last image for a PTS now supplies the interval, with the next timestamp's raw frame retained. Duplicate timestamps do not clear the previous valid interval's cache. When recording child compositions, the source pixels remain available until the root recording finishes. Each warm-up step returns buffers separately after committing feedback. A two-frame cache test checked array reuse across 29 steps and redrawing old images.

### Long 4K60 runs by scenario

The table records separate development runs. Each scenario started with a 30-second cold run followed by 10 minutes of continuous warm playback. The first warm 30 seconds came from the same frame log. Offset is the median audio time at first frame completion minus the beginning of the target interval. The two rows with video were baselines before improving buffer reuse and script communication. The other scenarios also ran at different stages, so the rows cannot establish a single passing final build.

| Scenario | Cold on time / 1,800 | First 30 s warm on time / 1,800 | Longest miss streak in first 30 s | Warm on time / 36,000 | Longest miss streak | First / last second offset, ms | Frame interval P95, ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 4K three passes + C# | 1800 | 1800 | 0 | 35853 | 62 | 8.07 / 4.24 | 21.934 |
| 4K video + three passes | 1508 | 1501 | 4 | 26755 | 67 | 11.38 / 9.62 | 30.826 |
| 4K 15-track mix | 174 | 70 | 227 | 1320 | 453 | 37.02 / 45.23 | 41.37 |
| 4K feedback | 1800 | 1800 | 0 | 35805 | 5 | 4.90 / 9.12 | 22.873 |
| 4K particles | 1788 | 1583 | 2 | 35758 | 2 | 5.69 / 5.53 | 20.565 |
| 4K two nesting levels | 1800 | 1800 | 0 | 35926 | 10 | 5.58 / 6.17 | 23.305 |
| 4K feedback + particles | 1800 | 1800 | 0 | 35978 | 4 | 4.55 / 4.69 | 20.404 |

Feedback with particles achieved 99.94% on time. Its longest streak of 4 misses still exceeded the limit of 1. Three passes with C# showed two pauses of about a second each. None met both the on-time rate and miss-streak requirements. In table order, cold first-frame timings were 1,090, 2,442, 4,150, 1,879, 2,393, 2,104 and 2,146 ms. Reopen timings were 392, 747, 1,702, 438, 749, 810 and 685 ms. Process working set sampled every 100 ms peaked at 942, 1,393, 2,330, 1,078, 539, 642 and 884 MiB respectively. The working set excludes some device textures and driver allocations.

The composition tree shares a history cache budget of 1/64 of available memory. The previous 64 MiB cap could not fit a single 4K RGBA32F texture. With the new budget, the feedback case recorded snapshots totaling 2,123,366,400 bytes, equivalent to 16 full-size history textures. History frame counts in the frame logs measure required recomputation on seeking. They cannot establish physical video memory use.

After buffer reuse and script batching, a separate `--no-wait` comparison measured workbench submissions. The 15-track 4K case achieved 1,365 cold and 1,422 warm frames on time. Three-pass video achieved 1,798 and 1,799. In the warm mixed run, P95 was 10.60 ms for script round trips, 14.46 ms for material upload, rendering and readback, and 13.57 ms for window drawing. These periods overlap and cannot be summed for end-to-end latency. Disabling the diagnostic synchronization wait prevented confirmation of GPU completion in the corresponding audio interval.

### Retest after script batching and decode buffer reuse

Each row began with a 30-second cold run followed by reopening for a warm run. Only the final three rows had 10-minute warm runs. The others ran warm for 30 seconds. Offset and peak working set cover the whole warm run. All rows used full quality except those labeled 1/2 or 1/4. All timelines ran at 60 fps with optional manual caps of 24 or 30 fps. Capped tests are reported separately and excluded from 60 fps results.

| Scenario | fps | Cold on time | First 30 s warm on time | Longest miss streak in first 30 s | 10 min warm on time | Longest miss streak in 10 min | Frame interval P95, ms | First / last second offset, ms | Peak working set, MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1080p 1/2 | 60 | 1795 / 1800 | 1798 / 1800 | 1 | — | — | 20.97 | 4.68 / 5.31 | 479 |
| 1080p full | 60 | 1796 / 1800 | 1798 / 1800 | 1 | — | — | 21.00 | 5.32 / 5.31 | 581 |
| 1080p 1/4 | 60 | 1799 / 1800 | 1796 / 1800 | 1 | — | — | 20.66 | 5.49 / 6.05 | 454 |
| 1080p 1/2 | 24 | 714 / 720 | 718 / 720 | 1 | — | — | 50.27 | 5.30 / 5.68 | 457 |
| 1080p full | 30 | 900 / 900 | 900 / 900 | 0 | — | — | 41.05 | 5.68 / 4.39 | 499 |
| 4K three passes and C# | 30 | 900 / 900 | 900 / 900 | 0 | — | — | 42.26 | 5.33 / 6.98 | 907 |
| 4K three-pass video | 30 | 900 / 900 | 899 / 900 | 1 | — | — | 41.88 | 6.95 / 8.23 | 1618 |
| 4K mixed | 30 | 900 / 900 | 850 / 900 | 18 | — | — | 41.57 | 9.07 / 7.33 | 2399 |
| 4K three passes and C# | 60 | 1773 / 1800 | 1799 / 1800 | 1 | — | — | 21.65 | 7.05 / 2.84 | 640 |
| 4K feedback | 60 | 1800 / 1800 | 1800 / 1800 | 0 | — | — | 22.36 | 6.55 / 5.68 | 772 |
| 4K particles | 60 | 1799 / 1800 | 1800 / 1800 | 0 | — | — | 20.51 | 4.79 / 5.69 | 536 |
| 4K two nesting levels | 60 | 1800 / 1800 | 1800 / 1800 | 0 | — | — | 21.99 | 6.02 / 6.40 | 637 |
| 4K feedback and particles | 60 | 1798 / 1800 | 1800 / 1800 | 0 | — | — | 22.61 | 4.57 / 8.29 | 719 |
| 4K three-pass video | 60 | 1793 / 1800 | 1800 / 1800 | 0 | 35985 / 36000 | 5 | 22.73 | 6.14 / 5.21 | 1398 |
| 4K mixed | 60 | 1167 / 1800 | 1047 / 1800 | 9 | 20575 / 36000 | 24 | 25.39 | 10.85 / 11.46 | 2397 |
| 1080p component case | 60 | 1800 / 1800 | 1796 / 1800 | 1 | 35975 / 36000 | 1 | 20.57 | 6.76 / 4.05 | 921 |

- **Single-pass 1080p.** Warm runs at half and full quality both submitted 1,800 frames. Each had two undrawn frames and all 1,798 drawn frames finished on time. The P95 of 37 seeks was 21.89 and 21.92 ms respectively. This run did not reproduce a substantial half-quality slowdown. Both missed the 1,799 target by one frame. A single comparison cannot establish that all machines and projects are free of jitter.
- **Individual 4K cases.** Three passes with C#, feedback, particles, two nesting levels and feedback with particles all met the frame count and continuity requirements for this 30-second warm test. For these five cases, long-run measurements are the development results above. The last round did not repeat the individual 10-minute tests.
- **Three-pass 4K video.** On-time frames over 10 minutes rose from 26,755 to 35,985. There were 4 undrawn frames, 1 early and 10 late. Frames 35,223 through 35,226 were late in sequence, followed by an undrawn frame, exceeding the consecutive miss limit. Median time from first draw to GPU completion was 4.65 ms and P95 was 5.90 ms.
- **Mixed 4K.** On-time frames over 10 minutes rose from 1,320 to 20,575. All 36,000 frames were submitted, 8,996 were undrawn and 6,429 late. Of the 27,004 drawn frames, 26,950 took longer than 16.67 ms from draw start to synchronous completion. Median time was 20.19 ms and P95 was 23.89 ms. Median audiovisual offset per minute ranged from 11.30 to 11.98 ms with no sustained increase. First frame took 4,234 ms on cold open and 1,686 ms on reopen. The 30 fps comparison saw a longest streak of 18 misses and a maximum frame interval of 312.66 ms.
- **1080p component case.** The long full-quality run had 18 undrawn frames, 2 early and 5 late. Median audiovisual offset per minute ranged from 4.00 to 4.79 ms. The 10-minute frame count and continuity met the target. The first 30 seconds had 1,796 on-time frames, below the short-run threshold.

**Consistent real-time 4K60 playback was still below target.** The scenarios above did not each receive three paired 10-minute cold and warm runs on the same build. The 37-seek data came from single-pass 1080p and cannot be extrapolated to all 4K scenarios. Further work should separately measure texture upload, compositing and waiting in Skia for the mixed case, and compare actual presentation times with synchronous waiting disabled. Increasing prefetch alone cannot compensate for window drawing that consistently takes longer than one frame.

## Build and regression tests

The Release build reported 0 warnings and 0 errors. Native CTest passed 5 cases on macOS arm64. With Metal, VideoToolbox, audio devices, 1080p tests, a real project copy and spectrum calibration data enabled, 11 managed test projects passed 1,623 cases with 0 failures and 0 skips. These included 592 desktop workbench and 278 export tests. Build script tests passed. Exported symbols of the media, rendering and three shader dependency libraries were verified in the Release desktop directory. This run produced no installer.

Built-in preset navigation was checked via headless mouse clicks and native windows. The two cases covering read-only fields and recovery from custom editor exceptions also passed three consecutive reruns. One full run raised a cross-thread exception in `DefaultRenderLoop.Add` during initialization of the Avalonia Headless session containing `StylePanelTests`. A separate full rerun did not reproduce it and the intermittent cause remains unknown. Full native inspection passed and produced 65 screenshots. The full inspection timeout increased to 150 seconds. Individual modes retained 60 seconds.

Independent calibration data served as the reference for the two-window spectrum check. The test signal was 24 seconds at 48 kHz, 16-bit stereo, with opposite-direction sweeps and noise in the two channels and silence from 10 to 10.5 seconds. An independent double-precision C++ FFT calculated a reference table per channel. Over 1,440 frames and 144,000 values, RMS error was `1.02e-8` and maximum error `5.96e-8`. No feature table from an external song was used.

## Rerunning the checks

Follow the [README](../../README.md) to build native libraries and restore dependencies first. Use the selected SDK from the repository root.

Set `NANOVIDEO_SPECTRUM_AUDIO` and `NANOVIDEO_SPECTRUM_FEATURES` in advance for external spectrum comparisons. Variables for a real project appear at the end of this section. Tests skip when their inputs are missing.

```sh
dotnet build NanoVideo.sln -c Release --no-restore
NANOVIDEO_TEST_METAL=1 NANOVIDEO_TEST_AUDIO_DEVICE=1 NANOVIDEO_TEST_VIDEOTOOLBOX=1 NANOVIDEO_TEST_1080P=1 dotnet test NanoVideo.sln -c Release --no-build
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release --no-restore -p:NanoVideoPlaybackProbe=true
probe=tests/NanoVideo.Desktop.Ui.Tests/bin/PlaybackProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests
"$probe" --quality-check
NANOVIDEO_PLAYBACK_EVIDENCE="$TMPDIR/half" "$probe" --half
NANOVIDEO_PLAYBACK_EVIDENCE="$TMPDIR/full" "$probe" --full
NANOVIDEO_PLAYBACK_EVIDENCE="$TMPDIR/fps-30" "$probe" --full --fps=30 --sequential
NANOVIDEO_PLAYBACK_EVIDENCE="$TMPDIR/fps-24" "$probe" --half --fps=24 --sequential
NANOVIDEO_PLAYBACK_EVIDENCE="$TMPDIR/uhd" "$probe" --uhd --long --sequential
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release --no-restore -p:NanoVideoNativeCheck=true
tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests "$TMPDIR/workbench"
tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests "$TMPDIR/graph-inspectors" --native-stack
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release --no-restore -p:NanoVideoInspectorProbe=true
tests/NanoVideo.Desktop.Ui.Tests/bin/InspectorProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests "$TMPDIR/inspector"
```

Enable real projects only in environments with reviewed scripts. Point `NANOVIDEO_TRUSTED_CASE_BASELINE` and `NANOVIDEO_TRUSTED_CASE` to the original and component project files respectively. Set `NANOVIDEO_CASE_EVIDENCE` to retain comparison PNGs. To run the stress copy, point `NANOVIDEO_TRUSTED_CASE` at that copy separately. Use `--trusted-case --profile` for offscreen recording and backward scrubbing comparisons, and `--trusted-case --sequential --long` for continuous playback. Choose a separate `NANOVIDEO_PLAYBACK_EVIDENCE` directory per run. The frame CSV is written after timing ends, recording five states of unrequested, undrawn, early, late and on time. Use `--no-wait` only to investigate synchronous waiting costs.
