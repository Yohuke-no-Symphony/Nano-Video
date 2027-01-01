# Export startup, sustained playback and particle scrubbing

[简体中文](gpu-playback-startup.zh-CN.md) · [GPU pipeline](gpu-pipeline.md) · [UI latency and background playback](ui-playback.md)

## Scope and procedure

Compare against `08f711a` in separate Release directories. Use the same project copy, media, SDK, device, viewport and settings for both builds. Keep generated media and diagnostic traces outside source control. Run one native window or export at a time per machine.

* **Export.** Begin each pair with identical clean copies. Run a first export, repeat on the same project and change one character in the nested caption before the third run. Use new output paths and empty absolute `NANOVIDEO_EXPORT_PROFILE` directories. Alternate the order of the builds. Measure `freezeMs`, `firstPacketMs` and `totalMs` from the start of job preparation. CLI launch and project open add time. A fresh project can still benefit from the OS file cache.
* **Preparation.** `freeze.RefreshMs` includes editor compilation. `RuntimeWaitMs` is the exposed wait after snapshot creation, while `RuntimeCompileMs` can overlap imports and copying. Similarly, music analysis overlaps other Worker preparation. Do not sum overlapping durations. A trusted current project with in-memory script sources can compile while freezing. Compare the result against the frozen inputs. Historical jobs and projects with assembly inputs compile from the snapshot. Keep script execution in the normal trusted path.
* **Playback.** Measure the first second separately. Each 600-second sample has 36,000 intervals on the audio clock. Count a frame once when its first window draw completes in its intended interval. Report early, late and missing slots, longest run of misses and longest gap between distinct completed frames. With `--no-wait` the draw callback does not force a GPU drain. Physical display scanout is outside this measurement. The canvas and composited texture remain 3840 × 2160 at Full.
* **Scrubbing.** Each round sends 120 seeks spaced by an 8 ms timer, reversing at the in point. The last seek and release share one UI turn. Vary the landing frame. Measure through the first draw of that exact frame, including old work still draining. Count intermediate draws and the gaps at both edges. Run with and without a particle layer on both the control and feedback project. Keep script calls, 120 Hz particle simulation and every required feedback step enabled.

## Reproduce

Build the native runtime and restore dependencies as described in the [README](../../README.md). Build the window probe with `dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoPlaybackProbe=true`. Set `probe` to the executable under the UI test project’s `bin/PlaybackProbe/Release/net10.0` directory. Use only reviewed copies with `NANOVIDEO_TRUSTED_CASE`. The probe grants trust inside its temporary settings and project scripts run with the current user's privileges.

```sh
NANOVIDEO_TRUSTED_CASE="$source" "$probe" --prepare-mixed "$video" "$newDirectory"
export NANOVIDEO_TRUSTED_CASE="$feedbackProject"
NANOVIDEO_PLAYBACK_EVIDENCE="$cold" "$probe" --trusted-case --sequential --long --cold-only --full --fps=0 --no-wait
NANOVIDEO_PLAYBACK_EVIDENCE="$warm" "$probe" --trusted-case --sequential --long --warm-only --full --fps=0 --no-wait
"$probe" --trusted-case --scrub-range 4 --full --rounds=30 --no-wait --particles
NANOVIDEO_TEST_UHD_SCRUB=1 dotnet test tests/NanoVideo.Export.Tests -c Release --filter FullyQualifiedName~FullResolutionParticleScrub
```

Use a 60 fps project and a 3840 × 2160, 60 fps video of at least 602 seconds. The generator adds video, a component and a nested caption, then saves a second variant with a feedback material. Generate once so both builds reuse the same IDs. The scrub endpoint is in source seconds. For a project starting at 231 s, use 233 to cover the next two seconds.

Use a new evidence directory per run. `--warm-only` first plays 30 seconds in the same window, then reopens the project. The probe records first draw and stable readiness separately, waits for initial import and compilation to settle, and fails on playback interruption. The main CSV covers measured slots. The attempts and ticks CSVs retain superseded work, wakeups, queue depth, audio and GC history. The dispatch CSV records when a background timer posts a UI callback and when the UI processes it. The timer runs every 50 ms with at most one callback outstanding. Files are written after playback. Unset `NANOVIDEO_PLAYBACK_EVIDENCE` for a control without the detailed trace. Process working sets, window Skia cache usage and feedback checkpoint bytes describe different allocations.

## Windows Intel results

Windows 10.0.26100 x64, Intel UHD Graphics driver 32.0.101.5972, virtual display, interactive session, ANGLE. Both builds used the installed .NET SDK 10.0.405 for runtime script compilation. The first packages lacked the app's built-in presets. The initial playback packages also expected 10.0.404. Only completed runs after correcting the relevant packaging issue enter the comparisons.

Native D3D11 decode and encode tests passed, including VP9 QSV. AV1 QSV returned `Function not implemented`. The first candidate texture suite stopped once in `gr_direct_context_flush_and_submit` with `0xC0000005`. The isolated retry and four subsequent alternating pairs passed the ten enabled tests per run. One optional feedback case was skipped. The crash remains unexplained.

Five alternating pairs per codec, size and encoder yielded 80 successful generated video and text exports across 1080p and 2160p. Each delivered all 60 video frames through GPU decode, composition and encoding, with zero application video readback. All 16 window tests also passed their three pixel checks. The following are 4K medians in milliseconds. No real project was transferred.

| Encoder | First packet, baseline → candidate | Total, baseline → candidate |
| --- | ---: | ---: |
| QSV H.264 | 1,105 → 1,147 | 2,855 → 3,337 |
| QSV HEVC | 1,616 → 1,602 | 3,840 → 4,197 |
| Media Foundation H.264 | 1,171 → 1,180 | 2,978 → 3,026 |
| Media Foundation HEVC | 1,414 → 1,451 | 3,296 → 3,344 |

These short exports did not get faster overall. Worker teardown took 488–539 ms in four of five candidate QSV HEVC samples and 537 ms in one baseline sample. The samples cannot establish the cause. They do not exercise the full music project freeze.

The three-pass material test used a silent monotonic clock. The table counts unique completed draws and on-time frames on **reopen**, out of 1,800 slots. Particle releases use 30 rounds of 120 seeks. All 240 rounds across both builds, both modes and both particle settings had intermediate draws and no component worker restart during motion.

| Compositor | Draws | On time | Particle median / P95, ms |
| --- | ---: | ---: | ---: |
| Default | 119 → 119 | 8 → 4 | 113.4 / 130.2 → 113.4 / 126.4 |
| RedirectionSurface | 1,081 → 1,075 | 149 → 136 | 55.9 / 73.1 → 59.7 / 72.3 |

Neither mode sustained 4K60. These observations do not establish physical display or WASAPI performance. The application compositor default is unchanged.

## Mac export

Apple M5 Max, macOS 27.3 arm64, .NET 10.0.404, Metal and VideoToolbox. The former 15-track project was unavailable. Starting from the 11-track copy, the fixture adds a 610-second H.264 test video, nested title, script component and feedback effect. The video repeats a two-second test pattern with a 30-frame GOP. This is a new workload. Comparisons below use identical inputs for the two revisions. No earlier project performance is used as a baseline.

Five pairs of 30-second 3840 × 2160 HEVC exports at 60 fps, in seconds. Each row reports the median of five runs per build. Each export encoded all 1,800 frames on the GPU with zero application video readback. Timing used a local clock marker at the first encoder packet. The separate plane audit was disabled. No script cache hits occurred on the first exports. All repeat and caption-only jobs hit the cache.

| Job | Freeze | Job to first packet | CLI to first packet | Job to verified output | CLI wall time |
| --- | ---: | ---: | ---: | ---: | ---: |
| First | 2.602 → 1.296 | 6.363 → 4.742 | 6.609 → 4.977 | 22.797 → 20.299 | 23.057 → 20.564 |
| Repeat | 0.729 → 0.745 | 2.439 → 2.292 | 2.656 → 2.520 | 19.529 → 19.281 | 19.772 → 19.527 |
| One character | 0.748 → 0.708 | 2.601 → 2.277 | 2.851 → 2.514 | 22.143 → 22.082 | 22.408 → 22.326 |

Cold freeze improved by 50.2% and first packet by 25.5%. The latter missed the 30% goal. The full job improved by 11.0% at the median. One candidate first export took 30.34 s versus 24.12 s for its baseline pair. Frozen image loading now runs alongside the other assets with one writer per group. Median asset preparation dropped from 1.261 to 0.707 s. The original file and PCM validation remain in place.

### Quality checks

A temporary native audit waited for conversion and hashed the active bytes of every Y and UV row, excluding stride padding, immediately before encoder submission. The first pair with concurrent image loading differed in Y on frame 94 only. UV and decoded video matched. Five additional paired two-second samples including frame 94 had equal raw planes. A complete 1,800-frame rerun also matched both planes, video timestamps, 1,408 AAC packet hashes and timestamps, one chapter, BT.709 limited-range tags and track metadata. The outlier has no confirmed cause. The final matched-input pair decoded at PSNR 47.11 dB and SSIM 0.993715. Hardware HEVC encoding can yield different reconstructed pictures for identical inputs.

## Mac scrubbing

Full resolution, simplification off. The feedback control removes only the added feedback track. The particle switch adds one more layer. Times are milliseconds, with the old and new medians followed by the old and new P95. The last column includes both edges of each drag.

| Extra layer | Median release | P95 release | Worst update gap |
| --- | ---: | ---: | ---: |
| Neither | 19.8 → 18.8 | 125.7 → 106.1 | 1,350.1 → 150.5 |
| Particles | 27.2 → 31.3 | 118.6 → 145.4 | 146.0 → 160.0 |
| Feedback | 50.0 → 31.9 | 116.1 → 101.3 | 169.9 → 171.7 |
| Both | 65.0 → 44.2 | 121.5 → 114.9 | 299.4 → 128.7 |

One baseline round without added layers had no intermediate draw. All 120 candidate rounds produced intermediate draws with no component process restart. In the combined case, the first jump fell from 1,195 to 662 ms. Across 30 landings feedback replay fell from 277 to 201 frames, and particle advancement at release from 1,550 to 213 ticks. Fewer simulation steps did not improve particle-only wall time. All four candidate groups met the 80 ms median and 150 ms P95 thresholds.

The controlled 4K case sought back from frame 240 to 83. Every pixel of that frame and the next 60 matched independent sequential evaluation and the baseline. The checkpoint pool used 13 → 16 slots within the existing 2 GiB budget. The new spacing needed seven replay frames at this particular landing, up from two. The following 60 frames required no replay. Stateful, canceled and edited-seed cases have separate tests.

## Mac native window

The 15-track composition ran at Full, 60 fps, no simplification, with the real audio clock. Each row covers ten minutes after a separate startup second. The first second was 60/60 on time in all six complete candidate runs. The worst minute is the minimum of ten consecutive one-minute counts. Memory is the first and last desktop working set sample in MiB. Measurements include retained diagnostics.

| Run | On time / 36,000 | Worst minute / 3,600 | Consecutive misses | Longest gap (ms) | Desktop MiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| Baseline first open, concurrent load | 35,593 | 3,405 | 57 | 320.7 | 1,126 → 1,333 |
| Baseline reopen | 35,982 | 3,595 | 3 | 63.9 | 1,542 → 1,710 |
| First open 1 | 35,994 | 3,598 | 1 | 34.9 | 1,389 → 1,577 |
| First open 2 | 35,986 | 3,596 | 1 | 32.6 | 1,302 → 1,439 |
| First open 3 | 35,993 | 3,598 | 1 | 37.8 | 1,615 → 1,620 |
| Reopen 1 | 35,991 | 3,598 | 1 | 32.4 | 1,428 → 1,610 |
| Reopen 2 | 35,990 | 3,597 | 1 | 39.0 | 1,437 → 1,615 |
| Reopen 3 | 35,995 | 3,597 | 1 | 32.0 | 1,455 → 1,608 |

All six completed candidate runs met 99.9%, at most three consecutive misses and a maximum 100 ms gap. The 51 missed slots were submitted but undrawn. No audio application queue empty transition was observed. Without detailed tracing, first open and reopen delivered 1,799 and 1,800 on-time frames over 30 seconds. Candidate first-open readiness took 7.85–8.05 s and reopen took 2.66–2.69 s. Component worker peak was 92.3 MiB and the sampled window Skia cache peaked at 36.6 MiB. These exclude other GPU allocations. Working sets grew by up to 188 MiB within ten minutes. Longer-term stability without tracing remains unmeasured.

The concurrent baseline included compilation activity. Its longest gap included 244 ms in script calls. Do not infer a controlled speedup from that row. Initial baseline reopening stopped after 0.36 s during asset import. The probe now distinguishes first draw from stable readiness. The application checks whether new child assets affect the active preview. A separate baseline audio startup returned CoreAudio -66678. A candidate attempt stopped after 483.98 s on a default audio route change. Earlier in that attempt a 1,004 ms gap coincided with a 1,008 ms gap between UI selections despite a submitted frame and no measured GC pause. Neither interruption is counted as a completed run. A long window stall remains possible.

### 72-track project

A separate 1920 × 1080, 60 fps project used the 03:51–04:21 range. Two pairs reversed the build order. First open / reopen on-time counts out of 1,800 were 1,736 / 1,800 → 1,395 / 1,510 in the first pair and 1,799 / 1,797 → 1,799 / 1,800 in the second. The poorest candidate first-open sample had a 232.5 ms gap and 225 ms of frame preparation. This scene did not consistently sustain 60 fps. Median / P95 release for 30 rounds was 21.1 / 36.9 → 29.3 / 37.3 ms. One paired 30-second H.264 export measured 5.00 → 3.19 s for freeze, 14.96 → 9.37 s to first packet and 33.32 → 27.54 s total.

The Windows comparisons preceded the last export-only image loading change. The Windows video and text fixture has no still image load. Concurrent image loading was tested on macOS only.

## Follow-up on window drawing during UI stalls

This comparison uses `7bcef1d` as the baseline and the same probe for both builds. During playback the Avalonia compositor checks the queue against the audio clock. The main preview and mirror track their last slot independently and replay the same Skia draw commands. Pausing and scrubbing still trigger drawing when the exact frame is ready. Prefetch depth is unchanged.

Run this on a copy of the 15-track Mac project above. Change 100 to 1000 to observe queue exhaustion. This test deliberately blocks the test window's UI thread.

```sh
NANOVIDEO_TRUSTED_CASE="$feedbackProject" NANOVIDEO_PLAYBACK_EVIDENCE="$stall" \
  "$probe" --trusted-case --sequential --full --fps=0 --cold-only --quick --no-wait --ui-stall-ms=100
```

The stall starts after 1.5 seconds when at least five submitted frames await drawing. Count distinct frames submitted before the stall whose first draw began after one refresh interval and completed before UI recovery. The probe fails on insufficient lead or fewer than two such draws. On-time counts cover three seconds after the startup second.

| Injected stall | Independent draws, baseline → candidate | On time / 180 | Longest draw gap (ms) |
| --- | ---: | ---: | ---: |
| 100 ms | 0 → 4 | 174 → 179 | 110.8 → 29.9 |
| 1,000 ms | 0 → 4 | 93 → 96 | 1,006.4 → 929.3 |

Two additional 100 ms candidate tests each drew four frames independently, with maximum gaps of 41.6 and 40.5 ms. During the one-second stall the last independent draw completed 82.2 ms into the stall. Publication after frame preparation and subsequent refills still depend on the UI. New frames stop arriving once the queue drains. The original one-second stall's trigger remains unknown. In normal 30-second playback, both baseline and candidate first opens had 1,800 on-time frames and the candidate reopen had 1,799. The six ten-minute runs above predate this change.

The 72-track project started at 230 seconds for the 03:51–04:21 measurement. One first-open comparison yielded 1,789 → 1,794 on-time frames and an 85.9 → 27.2 ms maximum draw gap. Maximum frame preparation also varied from 154.3 ms to 69.0 ms, so this pair does not isolate the effect of window drawing.

A separate integrated build included concurrent workspace changes. In one 15-track 4K60 first-open run without injected stalls, 60/60 frames were on time during startup and 35,993/36,000 during the next ten minutes. The worst minute had 3,599/3,600 on time. The longest draw gap was 39.46 ms with at most one consecutive miss. All seven missed frames expired after submission 81–89 ms ahead of time. The longest sampled UI dispatch wait was 0.214 ms. No audio queue exhaustion or simplified frames were observed. The desktop working set grew from 1,010 to 1,145 MiB including diagnostics.
