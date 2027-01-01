# GPU preview and hardware export checks

English · [简体中文](gpu-pipeline.zh-CN.md)

## Rerun on another GPU

Prepare the [build prerequisites](../../README.md). From the repository root on a signed-in desktop that can show a native window, run the matching line in PowerShell 7.2 or later. On a hybrid GPU machine, assign NanoVideo and the probe to the intended adapter. A remote session may change the display adapter.

```powershell
pwsh -NoProfile -File Tests/Build/Test-GpuPipeline.ps1 -Backend videotoolbox
pwsh -NoProfile -File Tests/Build/Test-GpuPipeline.ps1 -Backend qsv
pwsh -NoProfile -File Tests/Build/Test-GpuPipeline.ps1 -Backend intel_mf
pwsh -NoProfile -File Tests/Build/Test-GpuPipeline.ps1 -Backend nvenc
pwsh -NoProfile -File Tests/Build/Test-GpuPipeline.ps1 -Backend amf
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

## Measurements on 2027-01-01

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
