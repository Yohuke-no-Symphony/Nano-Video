# GPU preview and hardware export checks

English · [简体中文](gpu-pipeline.zh-CN.md)

## Rerun on another GPU

Prepare the [build prerequisites](../../README.md). From the repository root on a signed-in desktop that can show a native window, run the matching line in PowerShell 7.2 or later. On a hybrid GPU machine, assign NanoVideo and the probe to the intended adapter. A remote session may change the display adapter.

```powershell
pwsh -NoProfile -File tests/Build/Test-GpuPipeline.ps1 -Backend videotoolbox
pwsh -NoProfile -File tests/Build/Test-GpuPipeline.ps1 -Backend qsv
pwsh -NoProfile -File tests/Build/Test-GpuPipeline.ps1 -Backend intel_mf
pwsh -NoProfile -File tests/Build/Test-GpuPipeline.ps1 -Backend nvenc
pwsh -NoProfile -File tests/Build/Test-GpuPipeline.ps1 -Backend amf
```

The script builds Release and generates one-second H.264 and HEVC clips at 1080p60 and 2160p60, each in a project with a title. It requires no private content or script authorization. Each run gets a separate directory under `artifacts/gpu-validation/gpu-*/`. Use `-OutputDirectory` to select another directory. Use `-NoBuild` only with matching native libraries, tests and probe already built. For export checks without an interactive desktop use `-SkipWindow`. The window result will be `skipped`.

For 4K interaction timings append `-MeasurePlayback` to the matching command. The generated three-pass material project runs two 30 s playback passes and 30 round trips on the timeline. The playback fixture has no audio track and reports `playbackClock` as `monotonic`. Device clock and audio sync require separate checks. This option requires an interactive desktop and is incompatible with `-SkipWindow`. Keep the window visible. The `playback` and `scrub` entries report observed speed. The `passed` field covers correctness and does not guarantee real-time playback.

Send **report.json** and, on failure, the failing stage's log. Full verification requires all of the following.

- The command exits with zero, `passed` is true and `window` is `passed`. Check the OS, driver, adapter, decoder, actual encoder and window backend. Optional codecs have separate results.
- All four exports write 60 frames with `gpuFrames` equal to 60, `gpuVideoFrames` at least 60, zero `cpuVideoFrames`, `uploadedBytes` and `readbackBytes`, and an empty `gpuFallbackReason`. The window checks background colors and a white caption at frames 0, 48 and 12 in that order.
- Native checks compare color, rotation, alpha and per-plane PSNR. Diagnostic reads for pixel verification are separate from performance runs. Counters cover media, shader and encoder boundaries. They cannot exclude copies internal to drivers.

## Rendering and compatibility

Preview and the isolated Worker both record ordered commands through `FramePipeline`. Each owns a render device, scripts, feedback history and textures. macOS uses VideoToolbox and Metal. Windows uses D3D11VA, ANGLE and hardware frames on the same adapter. Vulkan materials share textures with the compositor. The window and mirrors borrow completed textures until the last reader releases them. The producer serializes disposal of retired pictures to avoid concurrent changes to Skia's resource cache on reopen.

Full-quality tests disable simplified drawing. The final canvas follows the selected scale while feedback and simulation keep the precision they require. The explicit lightning option retains its existing glow and trail simplifications. Scrubbing coalesces obsolete requests and reuses frames by source, device and presentation interval. Release only reuses a matching complete result. Export submits in order and keeps encoder settings, muxing and output verification.

Initial coverage is 8-bit SDR with limited-range BT.709 NV12 hardware encoder inputs. Alpha, software quality mode and incompatible formats keep their existing rules. Forced hardware failures must surface. Eligible Apple and Intel devices try the new path by default. Use process environment variable `NANOVIDEO_GPU_PIPELINE=0` for a comparison with CPU pixel handoff. Hardware codecs and Vulkan materials can still run. Unverified NVIDIA and AMD devices require `NANOVIDEO_GPU_PIPELINE=1` to opt in. The script sets and restores the environment.

## Asynchronous submissions and startup timing

Add `-InFlight 1`, `-InFlight 2` or `-InFlight 3` to the validation command, or set `NANOVIDEO_GPU_IN_FLIGHT` for the application process. Use 1 for synchronous composition, 2 for the default and 3 to test a deeper playback queue. Each session evaluates scripts, feedback and particles in sequence. The window receives complete frames from the current generation in order after the Metal queue or D3D11 device signals completion. A texture becomes reusable once the producer finishes and the last reader releases it. Limited budgets and older native runtimes use synchronous handoff. Dependencies across graphics devices still require synchronization. Export sizes its buffers separately by memory budget. Asynchronous color conversion retains at most one extra input until the next frame or final drain.

On Windows, use `-CompareCompositors` for three-second comparisons of four modes. Use `-Win32Composition RedirectionSurface -MeasurePlayback` to check window pixels, 30-second playback and scrubbing in that mode. For remote or virtual display issues, set `NANOVIDEO_WIN32_COMPOSITION=RedirectionSurface` for the desktop process only. Unset it to restore default selection. This affects composition for all application windows, so check transparent windows and multiple displays too. The probe requires ANGLE. The application keeps its normal rendering fallback order.

`playback.timing` counts slots never requested, replaced before execution, submitted without a draw, and those that became late before or after submission. `overlapped` counts pairs where evaluation began before completion notification for the preceding frame. Check `completionSignals` for actual asynchronous use. Window callbacks precede display scan-out.

Point `NANOVIDEO_EXPORT_PROFILE` at a separate diagnostic directory. Version 2 measures `firstFrameSubmittedMs`, `firstPacketMs` and `totalMs` from the start of snapshot preparation to frame submission, the first encoded packet and verified file commit, including queue time. Calls without a freeze timestamp start at the client. Packet timing comes from the native encoder and remains null for older runtimes. Device and encoder initialization, script loading, video probing, mixing and spectral analysis can overlap. Compatible audio copy establishes the duration before computing frame counts and chapters. Cancellation and failures drain active readers and GPU conversions.

## Asynchronous pipeline measurements on 2027-01-01

The code baseline was `59cf5a0`. The Apple and Intel devices are listed below. Both Mac builds used private project copies with identical scripts, including one explicit cast for a legacy time type. Concurrent builds and tests caused substantial load variation. Unless stated otherwise, playback counts actual native window draws without waiting for scan-out. Tests used full resolution, timeline cadence, all effects and the default two frames in flight.

| Window scenario | Expected | Submitted | Drawn | On time | Most consecutive misses |
| --- | ---: | ---: | ---: | ---: | ---: |
| Mac 15-track 4K60, first open for 30 seconds | 1,800 | 1,800 | 1,800 | 1,800 | 0 |
| Mac, reopened in the same window | 1,800 | 1,800 | 1,799 | 1,799 | 1 |
| Mac 4K60, 10-minute reopen on an intermediate build | 36,000 | 35,012 | 34,886 | 34,519 | 157 |
| Mac 39-track 1080p60, first open, 30 seconds from 03:51 | 1,800 | 1,800 | 1,800 | 1,800 | 0 |
| Mac, reopened in the same window | 1,800 | 1,769 | 1,679 | 1,679 | 60 |

The Mac used the audio clock. The 30-second 4K reopen recorded 1,800 asynchronous signals. Evaluation overlapped the preceding completion wait in 714 of 1,799 pairs. Worker time was 10.66 ms median and 15.36 ms P95. No simplification or video readback occurred in these runs. The 10-minute run had 503 unrequested slots, 485 replacements before execution, 126 submissions without a draw and 367 late frames. Short runs cannot predict sustained playback. The longest draw interval on the 1080p reopen was 1.02 seconds and its cause remains unresolved.

Windows Intel ran a generated three-pass material scene with a monotonic clock and no audio track. On the default compositor the 30-second warm run submitted 1,241 frames, drew 119 and met 2 deadlines. With `RedirectionSurface` it submitted 794, drew 790 and met 24 deadlines, with a median draw interval of 35.72 ms. Both imported completed textures through ANGLE with zero application readback. This session had a virtual display driver. Physical scan-out, system compositor transfers and audio playback were unmeasured. All four compositors had short probes, with longer runs for the two modes above. VideoToolbox, QSV and Intel Media Foundation passed all four export and window combinations. Each encoded 60 frames with a three-texture ring, queued conversion and zero application video readback.

| Full-resolution scrub, 30 rounds of 120 moves each | Median release | P95 release | Median longest gap per round |
| --- | ---: | ---: | ---: |
| Mac 4K near 4 seconds | 52.8 ms | 129.7 ms | 85.4 ms |
| Mac 1080p near 03:53 | 11.4 ms | 18.8 ms | 20.4 ms |
| Windows 4K, default | 187.0 ms | 254.8 ms | 413.8 ms |
| Windows 4K, redirection surface | 57.7 ms | 74.8 ms | 61.4 ms |

Every round showed intermediate frames with zero script process restarts during movement. The first Mac 4K seek to 4 seconds took 1.21 seconds including history replay. Release P95 improved on the earlier GPU handoff result. The median missed the 40 ms target.

A separate 4K copy with an extra particle track ran six stress rounds under concurrent load. Median release latency was 175.4 ms and P95 was 310.6 ms. All rounds showed intermediate frames at full particle precision without restarting the script process. These results are separate from the table above.

### Export startup and output checks

Times below are seconds from CLI launch to the first native encoded video packet and to process exit. Both isolated builds recorded the packet at the same point. All new-build columns use the corrected texture origin. Repeats used the same project copy in a new process. System load varied, particularly for the three runs during the full test suite.

| Mac scenario | Samples | Baseline first packet / total | New first packet / total | New repeat first packet / total |
| --- | --- | --- | --- | --- |
| 4K60 HEVC, 30 seconds, no concurrent tests | 1 set | 11.49 / 31.51 | 10.11 / 28.73 | 3.24 / 23.08 |
| 4K60 HEVC, 30 seconds, near the end of the suite | 1 set | 10.84 / 35.91 | 9.61 / 31.87 | 3.30 / 27.19 |
| 4K60 HEVC, 30 seconds, separate batches with the new build running alongside the full suite | Median of 3 each | 11.38 / 32.54 | 9.61 / 37.57 | Unmeasured |
| 1080p60 H.264, 03:51–04:21, separate batches | 1 each | 20.32 / 37.44 | 7.17 / 16.02 | Unmeasured |

With no concurrent tests, 4K first packet time fell 12.0% and total time fell 8.8%. The first export spent 4.51 seconds freezing the project, 3.15 seconds loading the worker pipeline and 20.20 seconds in the frame loop, about 89.1 fps. The repeat hit the script cache and spent 0.64 and 1.25 seconds on freeze and load. All five first exports used hardware decoding, GPU composition and hardware encoding for 1,800 frames with zero video readback. The three runs under load took 39.61, 37.57 and 35.83 seconds. A 30% reduction in startup and consistently faster-than-real-time exports remain unmet targets.

Before the texture origin correction, five alternating pairs on the 1080p60 segment at 03:51–03:54 measured the impact of cache state. Median baseline and development times to first packet were 10.46 / 9.47 seconds for fresh copies, 4.21 / 3.61 seconds for repeats and 4.76 / 4.10 seconds after changing one character.

A 4K translucent diagonal line test exposed a subpixel precision difference tied to offscreen surface origin. Matching the reference with `GRSurfaceOrigin.TopLeft` reduced mismatches on 180 NV12 frames from 54,216 of 2,239,488,000 bytes to zero. A separate 30-second run matched the SHA-256 hashes of active Y and UV rows before encoding for all 1,800 frames. Raw capture and hashing runs are excluded from timing.

All five 4K first exports and the 1080p first export matched their respective baselines on stream specifications, chapters, packet times and durations for 1,800 video and 1,408 audio packets. AAC payloads matched packet by packet. Four 4K pairs and the 1080p pair decoded to identical pixels. One 4K pair measured 49.12 dB PSNR and 0.996423 SSIM. The independent pre-encode check cannot establish pixel identity for every lossy output.

The initial window, scrubbing and hardware codec measurements preceded the origin correction. All five texture tests passed again on both Metal and D3D11 after the correction. The 30-second export comparisons above ran on Mac.

## Initial GPU handoff measurements on 2027-01-01

Release checks ran on an Apple M5 Max with macOS 27.3 and an Intel UHD Graphics device (8086:a788, driver 32.0.101.5972) on Windows x64. All seven native CTest cases passed on both machines. VideoToolbox, QSV and Intel Media Foundation passed all four combinations, including native windows and textures. VP9 QSV also passed. AV1 QSV initialization returned `Function not implemented`. NVENC and AMF are implemented and await hardware verification.

### Export

Three alternating pairs used the same encoder and output settings on each machine. Elapsed times include startup, project preparation, audio, writing and verification. The control used CPU pixel handoff in this development build. System load varied across runs. Isolated retests are listed separately. These comparisons do not establish a regression against an earlier commit.

| Case | CPU handoff | GPU handoff | Median change |
| --- | --- | --- | --- |
| Mac, 15 tracks, 4K60 video with feedback, 30 s HEVC | 224.41 / 189.60 / 213.74 s | 67.08 / 44.69 / 46.48 s | 213.74 → 46.48 s, down 78.3% |
| Windows, generated 4K60 video with text, 1 s HEVC | 5.812 / 5.061 / 5.522 s | 4.908 / 4.643 / 4.632 s | 5.522 → 4.643 s, down 15.9%, below the 20% goal |

Median sampled peak Worker working set was about 1,362 → 676 MiB on Mac and 1,191 → 1,003 MiB on Windows. In a separate 20-sample 4K single-material composition test, medians were 1.94 → 1.19 ms on Mac and 140.56 → 7.55 ms on Intel. This measures only the material and compositor handoff.

The isolated Mac 4K run took 32.39 s. Worker load took 6.69 s, audio 0.75 s, encoder open 2.61 s, the frame loop 19.76 s (91.1 fps), mux and verification 0.20 s. About 2.32 s elapsed outside the Worker measurement. All 1,800 frames used hardware decode and encode. Shader readback dropped from 179,159,040,000 bytes to zero. Small data uploads remained at 384 bytes per frame. Timings inside a frame overlap and cannot be summed.

The 39-track Mac 1080p60 project has no source video. H.264 exports over 03:51–04:21 took 36.99 → 20.49 s. An isolated run took 10.37 s with a 7.11 s frame loop. For 03:51–03:54, the first GPU export took 14.77 s and a subsequent run 4.82 s. Changing one character in the test copy took 10.58 s to export and a repeat took 3.93 s. Frame loops took 1.00 and 0.96 s, audio preparation 3.07 and 0.21 s, encoder open 2.57 and 0.11 s. Startup conditions differed, so the time difference cannot be attributed to the text edit.

Both 30 s outputs matched control timestamps and durations for 1,800 video and 1,408 AAC packets, and chapter boundaries matched. Per-frame comparisons of the lossy outputs gave PSNR 45.40 dB and SSIM 0.99290 at 4K, and 44.82 dB and 0.99138 at 1080p. Separate pre-encode tests found a maximum native decode RGB difference of 3/255 with identical alpha. Reverse seeks and following frames were checked against independent sequential playback in the particle and feedback fixture. The lossy files differ at pixel level.

### Native window

Each group ran 30 rounds of 120 seeks with an 8 ms requested delay, varying the landing after a round trip. All entries below are milliseconds. The gap column is the median of each round's longest update gap including the edges. Every GPU round showed intermediate frames and no script worker restarted during movement.

| Case | Median release | Release P95 | Gap |
| --- | ---: | ---: | ---: |
| Mac 4K full, CPU handoff | 83.2 | 325.4 | 128.8 |
| Mac 4K full, GPU handoff | 49.3 | 213.3 | 86.2 |
| Mac 4K full, CPU handoff with GPU wait | 92.9 | 212.1 | 124.6 |
| Mac 4K full, GPU handoff with GPU wait | 50.3 | 172.4 | 86.6 |
| Mac 1080p full, near 03:53 | 10.5 | 14.6 | 20.0 |
| Windows generated 4K three-pass material, GPU handoff | 203.6 | 253.5 | 415.9 |
| Windows same scene with GPU wait | 201.4 | 251.3 | 418.1 |
| Windows retest, CPU handoff, 4 rounds without intermediate frames | 384.8 | 474.3 | 883.9 |
| Windows retest, GPU handoff, 0 rounds without intermediate frames | 220.0 | 264.0 | 416.5 |

The Windows GPU retest submitted 1,390 frames and drew 110 in the window. Median evaluation after release was 25.2 ms and median dispatch to the window was 187.9 ms. Playback with an audio track failed with `Read default WASAPI output device (2147943568)` in this interactive session. Playback against a real audio device remains unverified on Windows.

Two of 30 standard Mac 4K callbacks exceeded 200 ms. The first jump from the beginning to 4 s took 1.03 s including history replay. Three separate resume checks took 11–55 ms to the exact frame and 216–268 ms to clock recovery. Retaining decoded NV12 planes costs extra memory. The native cache reached about 2.4 GiB here. Available memory and headroom limit the cache, so hit rates will vary. Full, half and quarter output held the selected scale through pause, movement and release. Auto remains adaptive.

The Mac 4K warm 30 s run drew 1,652/1,800 frames with 1,076 on time, 576 late and 148 undrawn. The longest run of missed deadlines was 36 frames. Two warm 1080p reopens showed 1,799 and 1,795 on time. These are native window draws against the audio clock. Physical scan-out, physical pointer motion and remote transport latency were not measured. Windows ran generated projects in an interactive session. Mirror, DPI, device loss and reconnect combinations have incomplete coverage. Sustained 4K playback, Windows scrubbing and tail latency need further work.

In the Windows three-pass scene without audio, the 30 s warm run moved from 40/1,800 drawn and zero on time with CPU handoff to 119 drawn and 12 on time with GPU handoff. The GPU run submitted 1,179 frames. In this script run median release was 188.7 ms and P95 was 258.6 ms. Window draws lagged far behind submissions. This machine also had a virtual display driver. Physical monitor cadence cannot be inferred from these results.

The Mac 15-track 10-minute warm 4K full-quality run used the audio device clock. Of 36,000 targets, 31,909 were submitted and 31,893 drawn. 16,412 were on time, 15,481 late and 4,107 undrawn. The longest streak of missed deadlines was 38. The goal of 35,964 on-time frames was missed. Every draw used a completed Metal texture with no simplification, shader readback or CPU video fallback. GPU composition took 5.34 ms median and 7.24 ms P95. Desktop working set grew from 1,147 to 1,286 MiB, slowing in the last part of the run. The probe retains per-frame samples, so one run cannot establish long-term memory stability.
