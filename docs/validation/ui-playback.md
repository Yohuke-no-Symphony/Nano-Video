# UI latency and background playback validation

[简体中文](ui-playback.zh-CN.md) · [Export startup and sustained playback](gpu-playback-startup.md)

## Measurement boundaries

The baseline was `64a8230`. Each build included the same staged track window state integration. Separate builds covered the baseline, UI changes alone, background production, and asynchronous pause. The final build also requests redraws ahead of the next compositor pass, isolates notifications by preview generation and allows interruption after a complete feedback step. All performance runs used native Release windows and separate project copies.

- **Input.** A worker posts pointer events to the Avalonia input queue every 8 ms. The timeline ruler captures the pointer, changes direction and releases it. Each of 30 rounds has 120 moves. The probe records posting, handling, cursor recording and first compositor draw. Each input counts through the first draw of its position or a newer one within that round. The probe also reports moves that actually drew. OS delivery before posting, display scan-out and speaker output are outside the measurement.
- **Playback.** The audio clock starts after priming. A session evaluates sequentially and publishes GPU completions in submission order. Full resolution retains a lead of at most six slots, with property results for the current slot and six more. Pausing or seeking revokes publication rights. An audio clock or silent monotonic clock drives selection. Frame rate limits retain the source timeline rate and feedback steps.
- **Injected stalls.** After 1.5 seconds and at least five submitted but undrawn frames, the probe blocks the UI. The prefetch count excludes the first refresh interval. New frames must be requested after the stall begins and submitted and drawn before the UI resumes. The report also checks GPU readiness and texture use. The last new draw must be within 100 ms of the end of a long stall.
- **Pause.** The probe separates command return, device stop with the final position, and drawing the exact paused frame. Resume waits for the previous device to finish. A newer seek takes precedence. Audio owner changes and shutdown still drain resources.
- **Fidelity.** Full resolution with simplification off keeps 120 Hz particle simulation and required feedback steps. `--no-wait` disables only the extra diagnostic GPU wait. The unprofiled input control cannot establish pixel parity or exact frame completion.

## Reproduction

Follow the [build steps](../../README.md) for the native libraries. Prepare both 4K cases with and without feedback using the [benchmark procedure](gpu-playback-startup.md) and at least 602 seconds of 60 fps media. Only run `--trusted-case` with a reviewed, trusted copy. Use a separate evidence directory per run.

```sh
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoPlaybackProbe=true
probe=tests/NanoVideo.Desktop.Ui.Tests/bin/PlaybackProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests
export NANOVIDEO_TRUSTED_CASE="$feedbackProject"
NANOVIDEO_PLAYBACK_EVIDENCE="$out/input" NANOVIDEO_TEST_POINTER=expanded \
  "$probe" --trusted-case --scrub-range 4 --full --rounds=30 --no-wait
NANOVIDEO_PLAYBACK_EVIDENCE="$out/stall" \
  "$probe" --trusted-case --sequential --full --fps=0 --quick --cold-only --no-wait --ui-stall-ms=1000
"$probe" --trusted-case --scrub --no-wait --resume
"$probe" --trusted-case --scrub-range 4 --full --rounds=30 --no-wait --particles
NANOVIDEO_TEST_SCRIPT_WINDOW=1 NANOVIDEO_TEST_POINTER=expanded \
  "$probe" --uhd --scrub-range 4 --full --rounds=6 --no-wait
NANOVIDEO_TEST_UHD_SCRUB=1 dotnet test tests/NanoVideo.Export.Tests -c Release \
  --filter FullyQualifiedName~FullResolutionParticleScrub
```

Set `NANOVIDEO_TEST_POINTER=1` for the normal timeline or `expanded` for visible animation channels and the property inspector. Add `NANOVIDEO_TEST_NO_PROFILE=1` to detach per-frame diagnostics after the first seek. For external stack sampling, enable tracing and set `NANOVIDEO_TEST_DISPATCH_ALERT=1` to log the process ID and time to standard error after a gap of at least 200 ms in window animation callbacks. Omit the pointer option to reproduce direct transport seeks. The generated `--uhd` and `--fhd --sequential` scenes accept `--silent-clock`. Use `NANOVIDEO_TEST_WIN32_COMPOSITION=RedirectionSurface` for the second Windows compositor.

## UI work and input response

A 900 × 500 headless test expanded the transform channels of a shape track. Over 60 captured position changes, the static timeline and hidden handles each went from 60 render calls to zero. The dynamic values and key indicators still rendered 60 times. The inspector reduced 61 identical result notifications for one source frame to one. Tests cover new results at the same time, preview revisions, generation changes, collapsing channels, script input and explicit refreshes.

The native Mac window received pointer events on the ruler of the 15-track project. All times below are in milliseconds. Each group includes all 3,600 moves and 30 pauses. The additional control with frame diagnostics disabled only measures interaction.

| Mac configuration | Cursor P95 | P99 | Max | Pause handler P95 | Pause to exact draw P95 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Baseline, expanded | 22.20 | 25.57 | 62.21 | 50.89 | 113.78 |
| UI only, expanded | 21.92 | 26.03 | 48.26 | 51.01 | 99.01 |
| Background producer, expanded | 21.64 | 26.14 | 44.69 | 49.74 | 98.22 |
| Asynchronous pause, collapsed | 21.05 | 24.90 | 29.04 | 0.13 | 95.91 |
| Final, expanded | 21.10 | 21.94 | 26.31 | 0.18 | 93.66 |
| Final, expanded without frame diagnostics | 22.82 | 26.92 | 37.70 | 0.16 | Unmeasured |

With expanded channels in the final build, the P95 for input queueing, handling, end of handling to recording, and recording to compositor draw was 0.034, 0.204, 7.70 and 12.39 ms respectively. Percentiles are not additive. Considering only moves that drew, post-to-draw P95 was 19.49 ms. Median pause handler duration was 0.098 ms. P95 for device shutdown and final position confirmation was 51.73 ms. A separate generated 4K case with the inspector and a floating script window produced 778 script window updates over six rounds. Cursor P95 across 720 inputs was 22.33 ms.

An intermediate collapsed-channel run had one 1,024 ms cursor spike. Recording to compositor draw took 1,018 ms and release took 807 ms in that round. The cause is unresolved because no stack sample covered the spike. A separate script-window test left the main preview hidden behind an editor tab. The corrected probe floats the editor and verifies an active preview.

A separate 15-round pointer test with stack sampling had cursor P95 of 23.78 ms and a maximum of 35.20 ms. The Mac main thread was waiting for events in 997 of 1,079 samples. Symbol coverage for managed code was partial. Sampling did not overlap the earlier spike.

## Mac full-resolution interaction and frame production

Apple M5 Max, macOS 27.3, .NET SDK 10.0.404. The 3840 × 2160 projects ran at 60 fps with 14 tracks for the control and 15 for feedback, each with an optional extra particle track. These bidirectional seeks went through the timeline API independently of the pointer runs. Entries show release to first exact draw at P50 / P95 in milliseconds. All 30 rounds per case drew intermediate frames, with zero script worker restarts. Some baseline runs overlapped other builds, so the code changes cannot explain the entire difference.

| 4K scene | Baseline | Asynchronous pause before compositor change |
| --- | ---: | ---: |
| Control | 20.00 / 109.53 | 16.38 / 95.62 |
| Extra particles | 27.88 / 132.43 | 22.59 / 130.87 |
| Per-frame feedback | 52.08 / 115.84 | 30.46 / 113.46 |
| Feedback and particles | 62.78 / 191.08 | 33.71 / 101.22 |

The final feedback and particle run measured 33.43 / 105.75 ms with a maximum of 115.67 ms. Waiting for the previous request took 5.55 ms at P95 and evaluation took 102.54 ms at P95. With expanded channels and ruler input, the feedback case went from 42.13 / 110.58 ms to 31.24 / 99.54 ms. A single reverse seek with immediate resume showed the exact frame at 25.67 ms and restarted the clock at 153.17 ms. Forward and rate-limited seeks reused the landing, drew it at 21.50 and 1.13 ms and restarted the clock at 232.28 and 218.73 ms.

A final sequential comparison without concurrent builds ran the baseline and final feedback and particle case for 30 rounds each. Release P50 moved from 39.35 to 39.75 ms, P95 fell from 122.47 to 114.80 ms and the maximum fell from 128.36 to 121.80 ms. Both had zero empty rounds, script worker restarts or pipeline changes. This is the primary comparison and shows no median improvement.

### Deliberately blocking the UI

| Version | Stall ms | Prefetched draws | Newly requested and drawn | Max draw gap over run in ms | On time / 180 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Baseline | 1,001.03 | 3 | 0 | 941.08 | 41 |
| Final | 100.47 | 5 | 0 | 21.46 | 180 |
| Final | 1,001.02 | 5 | 53 | 22.10 | 180 |

Prefetch covered the short stall. In the long stall, all 53 new frames had GPU completion signals and used prepared textures. The last new draw occurred 983.74 ms into the stall. The longest gap during the stall was 20.79 ms. Peak dispatcher delay was 984.53 ms. Controls could not handle input during the block and synchronized to the current clock on recovery. The baseline failed the new-frame assertion.

### Normal playback

Over 1,800 slots in 30 seconds the 15-track baseline, UI-only, asynchronous pause and final versions delivered 1,800, 1,754, 1,789 and 1,800 on-time frames. Baseline and final UI playback callback P95 were 0.084 and 0.080 ms, with maximum draw gaps of 30.94 and 26.46 ms. Invalidating only on slot changes delayed some ready frames. The final build can request a redraw before the next refresh and reads the clock again at draw time. Redraws rose from 11 in the intermediate version to 1,197, close to the baseline of 1,187.

Without detailed CSV tracing but with frame callbacks, the final 30-second run had 1,797 / 1,800 on time and a maximum gap of 42.79 ms. One intermediate control had only 1,334 on time and missed 112 slots in a row. Evaluation peaked at 365.75 ms, script round trips peaked at 235.37 ms and 350 slots had no requests. This isolated outlier cannot establish trace overhead.

### 72-track project copy

The 72-track 1920 × 1080 project ran at 60 fps over 03:51–04:21. Entries show the on-time count / maximum draw gap in milliseconds for each 1,800-slot run. The reverse-order check ran the final build before the baseline.

| Version | First open | Reopen | Reverse-order first open |
| --- | ---: | ---: | ---: |
| Baseline | 1,788 / 70.32 | 1,798 / 32.45 | 1,800 / 26.63 |
| Before compositor adjustment | 1,505 / 40.04 | 1,673 / 71.32 | Unmeasured |
| Final | 1,778 / 32.17 | 1,798 / 62.17 | 1,800 / 27.35 |

Of the 22 misses in the first final-build sample, three slots had no request, four were submitted but undrawn, three were late at submission and 12 became late after submission. The longest streak was 16 misses. Background work peaked at 104.82 ms. On reopen two frames submitted ahead of time never drew. Both builds were fully on time on the reverse-order check. The first-open results show no consistent improvement for this project.

### Six 4K60 runs with audio

Full-resolution playback used Metal and the audio clock with a 1790 × 830 device-pixel viewport (1790 × 836 for Reopen 2). The first second was measured separately, followed by 36,000 slots over 600 seconds. Reopening followed 30 seconds of playback in the same window. Each run required at least 99.9% on time, no more than three consecutive misses and a maximum draw gap of 100 ms.

| Run | On time | Worst minute / 3,600 | Consecutive misses | Max gap ms | Desktop working set start to end / peak MiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| First 1 | 35,931 | 3,541 | 59 | 1,001.91 | 1,367 → 1,599 / 1,599 |
| Reopen 1 | 35,920 | 3,541 | 59 | 1,002.17 | 1,401 → 1,538 / 1,538 |
| First 2 | 35,991 | 3,598 | 1 | 37.64 | 1,435 → 1,545 / 1,566 |
| Reopen 2 | 35,992 | 3,598 | 1 | 38.31 | 1,769 → 1,927 / 1,927 |
| First 3 | 35,890 | 3,539 | 59 | 1,011.40 | 1,125 → 1,294 / 1,294 |
| Reopen 3 | 35,905 | 3,514 | 20 | 382.01 | 1,597 → 1,690 / 1,690 |

Only the second pair passed. In aggregate, 215,629 / 216,000 frames were on time (99.828%). Of 371 misses, 34 had no request, 305 were submitted but never drawn, 16 were late at submission and 16 became late after submission. There were no early draws, simplified frames or application audio queue starvation events. Working sets were sampled every 10 seconds. The script process peaked at 92.4 MiB and the window Skia cache at 36.6 MiB, excluding other GPU allocations. Full tracing retains per-frame data in memory and does not establish steady-state memory usage over longer periods.

Stability regressed against the [previous six passing runs](gpu-playback-startup.md). The two series were not interleaved in the same time period, so these results cannot attribute that regression to a specific change. Follow-up runs do not replace the outliers.

- First 1 and Reopen 1 each had a one-second gap near seconds 122 and 438 respectively. Both submitted 60 frames in the gap. Dispatcher delay reached 1,003 and 1,001 ms. All 69 misses in First 1 were submitted 82–91 ms ahead of time.
- First 3 had a one-second gap near second 380 with 61 submissions. The maximum sampled dispatcher delay during that gap was only 0.044 ms. The fallback timer continued while window animation callbacks stopped.
- Near second 489 in Reopen 3, submission gaps reached 212 ms and dispatcher delay reached 289 ms. Injecting a UI stall establishes independent production but cannot guarantee continuous system composition.

A separate diagnostic run outside the six had 35,721 / 36,000 on time and a longest streak of 117 misses. A 1,020.38 ms draw gap near second 137 coincided with 61 submissions and a maximum sampled dispatcher delay of 0.06 ms. After 200 ms without animation callbacks a native stack sampler ran for one second. Of 70 samples, the main thread was waiting for events in 69. The `RenderTimerLoop` thread was in `AvnMetalRenderTarget::BeginDrawing` → `CAMetalLayer.nextDrawable` in 42 samples, including 41 waiting on a semaphore. The window was waiting for a drawable. The cause of its unavailability remains unresolved. A separate 788 ms submission gap occurred near second 177. Sampling may disturb timing and a single cause cannot be assigned to all misses.

## Fidelity and interruption

The 4K feedback and particle test sought backward from frame 240 to frame 83. Pixel comparisons matched sequential playback on the landing and all 60 following frames. Window checks covered full, half, quarter and automatic resolution, frame rate changes, immediate resume, a seek to frame 28 before pause completed, frame stepping and replay from the end. A manual quarter setting remained at quarter resolution through pause, drag and release. Original-size images before and after preview matched, as did six decoded export frames comprising 12,441,600 pixels. Headless tests covered detaching and reattaching the main view and mirror.

In 12 separate silent-sample runs against the native Mac audio library, median pause, final clock query and device destruction times were 32.63, 0.014 and 13.96 ms. Asynchronous pause moves device waiting out of the input handler. A controlled output simulated a disconnect. No system audio route changes were forced.

For the generated 4K case, three quarter-resolution runs capped at 30 fps each delivered 90 / 90 on time, and full resolution at 24 fps delivered 72 / 72. Grouping notifications by UI arrival initially reported source frame 104 outside the 24 fps cadence on a rate change. A repeat captured prior-generation notifications including frame 104. The probe now groups by playback session and preview generation with unchanged cadence and first-draw requirements.

## Windows Intel hardware

Windows x64 10.0.26100, Intel UHD Graphics, driver 32.0.101.5972, .NET SDK 10.0.405. The interactive desktop used a 1920 × 1080 virtual display and the silent monotonic clock. Only generated three-pass HLSL scenes ran here. Physical display, audio output and real projects remain unverified. Native D3D11VA 4K H.264 / HEVC decoding, QSV and Intel Media Foundation encoding passed. Temporary directories, tasks, processes and connections were checked after cleanup on both runs.

Each full-resolution 4K run covered 1,800 slots over 30 seconds. Entries show first open / reopen. Median warm draw intervals were 251.2 ms for the default compositor and 31.4 ms for `RedirectionSurface`. The product keeps the user's compositor settings.

| Compositor | Baseline draws | Final draws | Baseline on time | Final on time |
| --- | ---: | ---: | ---: | ---: |
| Default | 120 / 119 | 119 / 119 | 4 / 3 | 4 / 4 |
| RedirectionSurface | 1,055 / 1,058 | 1,106 / 1,109 | 89 / 160 | 75 / 105 |

Using redirection, all 72 slots at 4K full resolution with a 24 fps cap were on time. The 60 fps run fell short of real time. Warm draws increased while on-time frames decreased. The 4K scene never reached the five-frame lead needed by the formal stall test. A separate timed trigger saw 37 new requests, 36 new GPU draws and a 36.7 ms maximum gap over 1,001.5 ms. Median shader time alone was 24.1 ms against a 16.7 ms frame budget. This run failed the prefetch assertion. With only the generated canvas reduced to 1080p, the formal test passed with five prefetched draws and 54 newly produced GPU draws over 996.0 ms. All 180 frames were on time.

The following full-resolution 4K pointer tests used particles and expanded channels. Durations are in milliseconds. Every round drew intermediate frames, with zero script worker restarts and zero application readbacks.

| Version | Cursor P95 | P99 | Max | Release P50 / P95 | Pause to exact draw P95 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Baseline | 42.1 | 315.4 | 426.6 | 63.8 / 80.7 | 81.1 |
| Final 1 | 129.4 | 417.5 | 532.7 | 65.8 / 81.0 | 64.5 |
| Final 2 | 40.2 | 363.5 | 564.4 | 62.1 / 86.1 | 64.7 |

Both cursor P95 figures missed the 33 ms goal. Of 3,600 moves, 194 and 102 exceeded 100 ms. A few rounds started with a recorded cursor waiting 411–502 ms for composition. Input queue P95 was 0.69 / 0.73 ms. For moves that drew, posting to recording P95 was 8.85 / 8.91 ms. Physical-display tests are still needed to separate display scheduling from GPU contention.

## Local evidence

This run used the ignored directory `artifacts/gpu-validation/20270101-ui/`. Mac summaries split playback, input and release across `playback.csv`, `pointer.csv` and `drag.csv`. Each case has compressed JSONL and available raw CSVs. Files ending in `*.attempts.csv.gz` cover request to draw, `*.ticks.csv.gz` and `*.dispatch.csv.gz` cover playback callbacks and UI queueing, and `*.pointer.csv.gz` covers moves. Unprofiled controls retain only the data actually collected.

- The prefixes `oldUi`, `ui`, `cand` and `final` denote the baseline, UI-only, background production and asynchronous pause stages. The `accept`, `latest` and `long-` runs used final product code after the compositor change. The sequential particle comparison used `quietOldFX` and `quietNewFX`.
- `validation.log` records probe exits and `assertions.log` preserves failures. A normal exit indicates a completed run, independent of performance gates. `source.sha256` records code files from the last retest. Subsequent probe grouping and delay alerts changed only test code.
- For Windows, `intel-ui.zip` contains baseline and intermediate runs, and `intel-accept.zip` contains the final product retest. Evidence stays local.

Release builds succeeded. All 24 media, 18 architecture, and 57 selected export and frame pipeline tests passed. The full desktop UI suite passed 1,000 of 1,004 tests. Two `MainWindowTests` title separator assertions and two `SourceScopeTests` piano roll pixel assertions failed. Both groups also failed on the baseline. The expectations remain unchanged. See `uiFull7.log`, `base-title.log` and `base-source.log`.

## Follow-up on presentation and seeking

The reference build was `3688682`. Both builds included the same staged track window state change. The macOS Release probe used separate project copies and a 1790 × 830 pixel viewport. Window counters stop at an Avalonia drawing callback. They cannot measure physical scan-out, speaker output or the time spent inside a single platform API.

### Reproduce the diagnostics

Use the Release probe above with a separate evidence directory for each run. Use `--trusted-case` only for a reviewed local project copy. The generated window control needs no project.

```sh
NANOVIDEO_PLAYBACK_EVIDENCE="$out/window" "$probe" --window-only
NANOVIDEO_PLAYBACK_EVIDENCE="$out/play" NANOVIDEO_TEST_DISPATCH_ALERT=1 \
  "$probe" --trusted-case --sequential --full --fps=0 --no-wait --long --cold-only
NANOVIDEO_TEST_SEEKS=1 "$probe" --trusted-case --scrub-range 4 --full --particles --rounds=12 --no-wait
```

- Use `--warm-only` for a 30-second preparation followed by a reopen. Unset `NANOVIDEO_PLAYBACK_EVIDENCE` to retain the frame summary without detailed tracing. Compare `NANOVIDEO_GPU_IN_FLIGHT=1` (synchronous), `2` (default) and `3` separately from the six-slot playback lead.
- Join `.attempts.csv` and `.presentation.csv` by session, generation and slot. The visual identifies the main view or a mirror. A blank request timestamp denotes a draw without a pending invalidation from this visual. Selection reads the clock again after canvas acquisition. The refill target, wake time, GPU readiness, publication and first draw are independent events.
- `.resources.json` holds sampled process and GPU counters, slow operations and the last 512 GPU events. Texture IDs are local to the trace. The tests output detailed traces only on request. The observed cache, active textures, feedback checkpoints and process working sets overlap and must not be added together.
- For each landing inspect `releaseTiming.history.videoReads` and `videoWaitMs`. A prefetch can overlap feedback replay. Only the wait observed by the consumer contributes directly to blocking that consumer. The seek probe reports the first random jump, a repeat after moving away, reverse jumps and deterministic random positions.

### Windows control

Run from an interactive Windows desktop with the matching SDK and native dependencies. Use `pwsh -NoProfile -File tests/Build/Test-WindowsPresentation.ps1 -Backend nvenc`. Other backend options are `qsv`, `intel_mf` and `amf`. Use `-ProbeDirectory` for a prebuilt directory, `-Quick` for a smoke test and `-CompareParticles` to isolate the two optimizations. Set `NANOVIDEO_D3D11_DIRECT_OUTPUT=0` or `NANOVIDEO_D3D11_IMPORT_CACHE=0` to disable a path in an individual probe process. The system compositor settings remain unchanged.

On an RTX 3090 Ti, sharing failed in the SSH session. The interactive desktop passed. The results below use generated three-pass 4K scenes, a silent monotonic clock, 30 seconds per phase and a 100 Hz desktop. No personal projects or media were sent. The two RTX configurations use the same test package. The direct attachment and copy paths agreed byte for byte on 36 frames including odd sizes.

| RTX 3090 Ti | Default | RedirectionSurface |
| --- | ---: | ---: |
| On time out of 1,800, cold / warm | 1,799 / 1,800 | 1,800 / 1,800 |
| Longest gap in ms, cold / warm | 30.55 / 30.11 | 30.40 / 25.09 |
| Input to cursor or newer P95 in ms | 21.18 | 20.88 |
| Release to accurate draw P50 / P95 in ms | 17.14 / 21.18 | 32.96 / 43.13 |
| Pause to accurate draw P95 in ms | 24.93 | 28.46 |

Under default composition, the two changes reduced new texture imports across both phases from 3,829 to 16. Warm import P95 fell from 0.151 to 0.069 ms. On-time counts were unchanged and the longest gap increased from about 24 to 31 ms. Both paths had zero CPU readback. The redirected 1080p and 4K runs produced and drew 54 and 55 new GPU frames during a one-second UI stall. D3D11VA passed six decode cases including 4K H.264 and HEVC. NVENC synchronous and queued H.264 and HEVC tests used 640 × 360. AV1 encode was unavailable. These checks do not establish 4K encode throughput.

On the Intel integrated GPU the 30-second default runs drew 119 frames each. The minimal window alone drew 88/1,800 with default composition and 1,776 with redirection. The virtual desktop affects these figures. No physical Intel display or audio device was validated.

| Intel, RedirectionSurface | Reference | Candidate |
| --- | ---: | ---: |
| 4K60 drawn, cold / warm | 1,097 / 1,102 | 1,117 / 1,121 |
| Warm texture import P50 / P95 in ms | 0.626 / 0.966 | 0.303 / 0.498 |
| Warm Vulkan fence P50 in ms | 24.945 | 24.753 |

Only 61 / 65 of the 1,800 candidate slots were on time. The fence alone exceeded the 16.67 ms frame budget. 4K24 held 72/72. The 1080p stall produced 50 new draws. The 4K case reached only one of the required five prefetched frames. Across three 30-round particle trials, release P95 was 79.89 ms. Cursor P95 / P99 were 39.39 / 320.14 ms with the changes enabled and 38.80 / 45.25 ms across two trials with both disabled. Long fence waits also occurred on the reference build. Keep the individual switches for further comparisons. Hardware decode, QSV, Intel Media Foundation encode and the native ABI checks passed. Both Windows test directories and their temporary tasks were removed.

### macOS playback results

On the M5 Max, the 15-track 3840 × 2160 project ran at full resolution with audio. An initial isolated redraw comparison kept 1,800/1,800 on time and reduced repeated draws from 1,199 to 24. The combined build repeated 164 draws in another 1,800/1,800 pass. The in-flight limits 1, 2 and 3 yielded 1,714, 1,800 and 1,791 on-time draws in separate 30-second trials. The asynchronous paths had at most one outstanding completion signal. The default remains 2. The one-second UI stall included 53 newly produced GPU draws. Both 100 and 1,000 ms stall tests held 180/180. The 24 and 30 fps controls held 72/72 and 90/90. Two half-resolution short runs each drew 179/180.

On the separate 72-track 1920 × 1080 project copy from 03:51 to 04:21, results depended on test order. The last paired reference and candidate had 1,512 / 1,625 and 1,539 / 1,526 on-time slots for cold / warm. Longest gaps were 74.04 / 81.26 and 57.18 / 43.07 ms. In a reverse-order trial the candidate reached 1,132 / 1,689 and the reference reached 1,573 / 1,555. This workload still misses deadlines. A reference reopen also had a 1,009 ms draw gap while 58 new frames were submitted.

The following are the six scheduled 10-minute runs with detailed tracking. They precede the separate recovery experiment. The target for each run was 99.9% on time, at most three consecutive misses and a maximum draw gap of 100 ms. All six had zero early frames, zero empty-audio transitions and zero simplified frames.

| Run | On time / 36,000 | Drawn | Consecutive misses | Longest gap in ms | Redraws |
| --- | ---: | ---: | ---: | ---: | ---: |
| Cold 1 | 35,946 | 35,946 | 1 | 39.13 | 6,077 |
| Reopen 1 | 35,973 | 35,973 | 1 | 33.27 | 2,066 |
| Cold 2 | 35,837 | 35,838 | 68 | 1,155.81 | 3,043 |
| Reopen 2 | 33,324 | 33,868 | 507 | 1,389.42 | 4,978 |
| Cold 3 | 34,902 | 35,060 | 195 | 1,012.64 | 3,645 |
| Reopen 3 | 35,849 | 35,868 | 59 | 1,010.93 | 6,367 |

Only the first reopen passed. Across 216,000 slots there were 211,831 on time (98.070%), 2,858 missing requests, 589 submitted but undrawn frames and 722 late draws. The earlier six runs reached 99.828%. Repeats fell from 143,211 to 26,176. The measurements do not establish improved long-run stability. An additional 10-minute run without detailed tracking reached 35,956 on time and a 41.37 ms maximum gap. A separate development run overlapping builds reached 35,919 and 109.11 ms. Desktop working sets in the six runs ranged from 1,068 to 1,687 MiB and component processes from 78 to 93 MiB. Window caches were sampled separately.

Cold 2 had two gaps of 1,006 and 1,156 ms. The producer submitted 60 and 69 frames within them. The first gap preceded the next recorded invalidation. In the second, the request waited 1,155 ms for the render callback. The UI heartbeat remained within 0.073 ms. Reopen 2 instead had a 1,387 ms production interval with 65 feedback steps, 940 ms of script calls and 285 ms of video access. Host load rose during the run. The trace does not establish its cause.

### Mac interaction and fidelity

The feedback-free fixture removes just the test feedback track from a copy. Each row uses 30 rounds of 120 moves, no delay before release and full resolution. Every round displayed intermediate frames. There were no script worker restarts or changes of pipeline.

| Release to accurate draw | P50 in ms | P95 in ms | Maximum in ms |
| --- | ---: | ---: | ---: |
| Control | 16.08 | 55.46 | 78.79 |
| Additional particles | 22.12 | 78.17 | 89.85 |
| Feedback | 34.76 | 92.02 | 96.99 |
| Feedback and particles | 40.16 | 71.49 | 92.47 |
| Same mixed case, release rebuild | 38.75 | 81.60 | 85.80 |
| Mixed case, routed ruler events | 44.52 | 80.14 | 85.61 |

The direct mixed reference P50 / P95 were 46.88 / 118.44 ms. The 40 ms median target was not reliable across repeats. The routed cursor P95 / P99 / maximum were 21.41 / 22.55 / 36.92 ms with no input over 100 ms. Pause to the accurate frame P95 was 108.36 ms. On three immediate resume checks the first exact frame took 4.60–43.25 ms and the clock advanced after 185.87–262.01 ms. A first cold jump to frame 237 cost 711.60 ms. Returning to it cost 19.49 ms.

The resolver retains the exact decoded interval until the recording ends. Independent full-resolution inputs can start before feedback or other layers finish. A wider speculative window raised P95 to 129.08 ms and was discarded. On Apple hardware the retained policy uses the existing eight-frame range and byte budget. It reserves space for actual requests and only supplements expensive intervals already decoded. Feedback checkpoints preserve the second boundaries and can retain a completed predecessor for a revisit.

The 4K reverse jump from 240 to 83 and the next 60 frames matched sequential pixels. The tests cover manual full, half and quarter output plus automatic mode, pause, immediate resume, expanded channels, the inspector, generated script window and headless mirror reattachment. The before/after CPU H.264 export comparison found zero changed pixels across six decoded 1080p frames and six decoded 4K frames (62,208,000 pixels total).

### Playback recovery and evidence limits

Run `NANOVIDEO_TEST_RECOVERY=1 "$probe" --trusted-case --profile` with the reviewed mixed 4K60 fixture. Each trial requests 15 jumps across 24, 65 or 82 intervening frames and checks the following sequential frames. Measure through GPU readiness, then read back all 31 full-size frames for comparison. The serial and overlapping builds ran in A/B/B/A order.

| Intervening frames | Serial median, ms | Overlapped median, ms |
| ---: | ---: | ---: |
| 24 | 140.70 | 92.02 |
| 65 | 337.62 | 233.77 |
| 82 | 425.39 | 281.62 |

Each run replayed 855 feedback steps with 5,985 feedback script calls. All four sets of frame digests matched. Independent final video input can overlap sequential feedback evaluation during recovery. Inputs shared with feedback retain their existing order. Regular follow-up requests had medians of 12.22 and 13.35 ms. These are injected gaps, so the timings measure recovery cost only.

The ten-minute `--window-only --long` control drew 35,954 times with a maximum gap of 79.00 ms. No 200 ms alert triggered a stack capture in that run. A separate short Metal System Trace recorded command buffer submissions and presentation requests. It did not capture the long stalls. Two subsequent attempts to repeat native long playback after the recovery change failed at startup with `Avalonia.Native` RenderTimer error `-6661`. The Mac was locked with zero active displays. The earlier six runs remain the native long-playback measurements. The final recovery path has no new native Windows long-playback result.

The integrated Release solution built without warnings. Focused results include 7 native tests, 18 architecture tests, 172 rendering tests, 103 media tests, 3 additional device audio tests, 192 desktop tests and 46 export pipeline tests including the recovery cases. The external spectrum reference was unavailable. In a separate five-test desktop selection, four existing assertions still failed. The local `artifacts/gpu-validation/20270101-present/` directory holds Mac logs, compressed timelines, the short trace, `mac/recovery.csv`, the Intel archive and RTX reports. No private projects are included in the Windows bundles.

A final windowless `--trusted-case --profile` run used the 15-track 3840 × 2160 fixture and VideoToolbox. For 80 samples after warm-up the median and P95 of preparation and recording were 17.28 and 22.00 ms. Script processing took 10.68 and 13.42 ms. Samples at indices 60, 61 and 89 matched both the repeated requests and an independent render. This probe excludes window presentation.
