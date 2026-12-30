# 4K60 playback and GPU resource reuse

[简体中文](gpu-playback-reuse.zh-CN.md) · [Scene evaluation and presentation](../scene-rendering.md)

2026-12-30 to 2026-12-31. Apple M5 Max, 128 GiB, macOS 27.3 arm64, .NET SDK 10.0.404, Release, native ABI 2. Baseline `7fc40c8`. The workbench uses Avalonia and Skia Metal, VideoToolbox decodes video, and Vulkan through MoltenVK runs HLSL.

## Timing

The [previous acceptance criteria](gpu-playback.md#quality-and-timing) require 1,799 of 1,800 on time over 30 seconds, 35,964 of 36,000 over ten minutes, no two consecutive misses and no accumulating audio drift. Also report the gap to zero misses and the number of intervals over 25 ms between new completed pictures. Two pictures in their correct windows can still be more than 25 ms apart.

The three-pass scene retains the material, 4K video, MIDI and audio. The 15-track composition adds feedback, nested compositions, scripts, text and spectrum rendering. Each run uses an independent local project copy. Measure 30 seconds on first open, then reopen in the same window for ten minutes. Exclude the first second of both phases. Use Full at 60 fps. The automatic budget per Skia context changed from 1,518.75 to 2,025 MiB. The canvas and composite textures are 3840 × 2160. The native viewport ranged from 1790 × 826 to 1790 × 830 physical pixels. Display scanout at 4K was not measured.

Read the audio clock after the first window draw and GPU completion. Frame n counts once in the half-open interval `[n / 60, (n + 1) / 60)`. Compare absolute boundaries to avoid rounding across a deadline. Early, late and undrawn frames all count as misses. Preparation, composition and drawing can overlap, so their percentiles cannot be added.

## Measurements after engine separation under concurrent load

These results use `0ffccd5` and this change. Probes ran sequentially while the computer handled other tasks. The on-time count, worst streak and zero-miss goal remain reference points. Release checks cover pixel equivalence, seek recovery and functional regression separately. Neither workload has demonstrated sustained full-resolution 4K60.

| Workload and revision | First 30 s | On time after reopening | On time | Late / undrawn | Worst streak | Gaps > 25 ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Three passes before the due-frame change | 1,800 / 1,800 | 35,848 / 36,000 | 99.58% | 84 / 68 | 64 | 56 |
| Three passes, final version, partial sample | 1,798 / 1,800 | 15,213 / 15,240 | 99.82% | 7 / 20 | 12 | 133 |
| 15 tracks, final version | 1,798 / 1,800 | 34,800 / 36,000 | 96.67% | 650 / 550 | 152 | 559 |

- The most recent complete three-pass run fell 116 frames short of 35,964. It missed 150 in the first 90 seconds and two afterwards. The final long run failed the duration check. After 615.013 seconds of wall time the transport still reported playback at 255.170 seconds. The partial row covers 254 complete seconds after warmup. It cannot establish a ten-minute rate. Two new 30-second runs completed with 1,799 and 1,798 frames on time. The cause of the clock stall remains open.
- The 15-track run fell 1,164 frames short. It missed 1,156 in the first minute and 44 over the next nine. For submitted samples, P95 request to submission was about 50.0 and 13.2 ms respectively. P95 video access was 21.0 and 1.0 ms, and scripts took 13.7 and 4.6 ms. Window drawing alone cannot explain these peaks.
- Before the due-frame change, the 15-track run delivered 25,013 of 36,000 on time. Window replay began before background composition completed on 3,457 frames. The window even finished first on 908. Checking the audio clock at submission now leaves already due frames to the window at full quality. The recorded counts fell to 112 and 22. Future frames can still become due after queuing. Different background loads prevent attributing the entire change to this adjustment.
- CPU samples cover selected compiler, test and indexing processes every two seconds. Peak use reached 1,046.7% during the complete three-pass run and 1,157.0% and 93.7% during the two 15-track runs. About 100% represents one core. The sampling excludes other applications, GPU load and scheduling effects. It cannot identify the cause of an interruption or predict idle performance.

## Experiments

- History snapshots pin the current and previous state. Each live history can reuse two unreferenced allocations after checking layout and device and reinitializing the contents. In the 15-track case, median shader times for frames 1 and 2 modulo 60 fell from 11.69 and 11.04 ms to 7.38 and 7.12 ms cold, and from 9.57 and 9.45 ms to 7.98 and 6.74 ms warm. The overall warm median went from 6.30 to 6.82 ms. The benefit concentrates around checkpoints.
- Convert or repack eligible inputs directly into the mapped Vulkan upload buffer. One matching 3840 × 2160 RGBA8 input avoids a 31.64 MiB copy. First use, layout changes and fallback retain independent inputs. In a 30-second warm three-pass run, shader P50 / P95 went from 3.33 / 6.26 to 2.89 / 4.73 ms.
- The Metal queue reuses matching textures after all frames, views and imported images release them. With one idle texture, warm composition medians were 1.74 ms for video and 9.16 ms for the 15-track project, above the latter's 7.76 ms baseline. Keep at most one batch of three idle textures to accommodate batched releases. Release idle storage on resize or shutdown.
- Delaying window invalidation still produced about 1,200 redraws in 30 seconds. That experiment was discarded.
- Catch-up can evict both ends of a video presentation interval. Reusing both buffers reduced the number of distinct current-frame arrays in a 30-jump test from 30 to at most three, including the decode in progress. Published frames and outstanding readers retain their pixels.

## Sequential prefetch

With a three-frame lead, four undrawn video frames were exactly 3,600 frames apart. Their textures appeared ready about 41 ms early based on adjacent audio offsets. Frame 34,133 was late and the next one undrawn. The cause of this periodicity remains open.

The 15-track case missed frames 1,659 through 1,669. A script round trip reached 32.98 ms. Request to submission reached 65.16 ms, exceeding the 50 ms lead. Replaying commands before the background result was ready took up to 13.26 ms including GPU synchronization. Three undrawn windows counted as misses. History recovery omitted nine independent layer draws across three warmup steps. Displayed frames retained full quality and all effects.

Prime a batch of three, then allow one more batch during uncapped Full playback after the audio clock starts. The horizon is at most 100 ms and six frames. Inspector and nested composition results cover the current frame and both batches. Capped and automatic modes retain their previous horizon. The audio clock still selects each picture.

In the 15-track warm 30-second comparison, 1,518.75 MiB yielded 1,798 on time with background P50 / P95 of 13.14 / 17.35 ms. At 2,048 MiB, 1,800 were on time at 8.58 / 13.53 ms. The sampled peak of about 1,917 MiB corresponds to 61 full-size BGRA canvases. The automatic target adds room for one batch of three. Manual budgets remain user controlled. Idle Metal textures, shader history and video storage are accounted for separately from the Skia cache.

## Scrubbing

In a native window, request frames 60, 61, 89, 60, 119, 91, 121, 90, 31 and 89 through the workbench scrub interface. Wait for each GPU completion. Then send 60 moves about 16 ms apart, reversing direction twice per round trip, with steps of one or six frames. Release at frame 73, outside both sequences. Check the final picture and watch for stale completions for a further 100 ms. Timing starts with the workbench request and excludes physical pointer capture.

| Case | Median of ten seeks, before → after | New pictures during drag | Release latency |
| --- | ---: | ---: | ---: |
| Three passes, step 1 | 129 → 119 ms | 0 → 35 | 315 → 162 ms |
| Three passes, step 6 | Same | 0 → 9 | 308 → 124 ms |
| 15 tracks, step 1 | 640 → 179 ms | 0 → 9 | 777 → 219 ms |
| 15 tracks, step 6 | Same | 0 → 6 | 787 → 193 ms |

This is one paired sequence. Cache hits, coalescing and background load affect the results. Isolated three-pass seeks took 134 and 119 ms across the two integration runs. The larger improvement was in continuous scrubbing. Replace only pending targets during motion. On release, interrupt obsolete root warmup after a complete feedback step so the next request can reuse valid state. Share original video pixels across the composition tree by source presentation timestamps. Always evaluate the content. In the three-pass seeks median video access took 109 ms, window drawing 0.57 ms and GPU wait 1.27 ms. Changing the view alone cannot eliminate decode latency.

The 15-track case replayed 349 source frames with one-second checkpoints. Fixed 100 ms spacing reduced this to 171 but evicted useful earlier state, forcing a replay of 31 frames when returning to frame 31. The final policy divides the last second before a seek into at most ten intervals, targeting at most half the budget per second at the latest snapshot size. Playback keeps the usual one-second cadence. Total replay was 185 frames with no warmup on the jump back to frame 31. History still advances at source cadence. Fast scrubbing of complex scenes still stalls.

## Quality and lifetime

Compare frames 0, 60, 61, 62 and 89, then return to 60. Draw the same recording directly and through a texture actually imported from the independent queue. Each case reused textures on the last five samples. The last read followed producer shutdown. All 99,532,800 pixels matched byte for byte in BGRA. Repeating with the earlier native library produced the same SHA-256 per frame. Tests cover retained mirror references, canvas changes and queue shutdown.

Separate jumps to frames 60, 61 and 89 of the 15-track project matched independent uncached draws. Offscreen checks compared full-size output and decoded H.264 exports before and after preview. Six three-pass 4K frames matched across 49,766,400 pixels with zero source timing error. Readbacks and export ran outside playback timing.

After engine integration, the Release build completed with no warnings or errors. All 100 focused tests passed. The full suite on `4b0694b` plus these changes passed 1,787 tests with no failures or skips. All five native CTest cases passed. Windows hardware was not tested in this run.

## Reproduction

Follow the [native workbench setup](gpu-playback.md#rerunning-the-checks) for Release libraries, the probe and reviewed local projects. Set `NANOVIDEO_TRUSTED_CASE` and an output directory `out` for each scene. Run sequentially without concurrent compilation or GPU load where possible.

```sh
"$probe" --trusted-case --compare-cache
"$probe" --trusted-case --profile
"$probe" --trusted-case --scrub
NANOVIDEO_PLAYBACK_EVIDENCE="$out" "$probe" --trusted-case --sequential --full --long
```

Each row of `Full-cold.csv` or `Full-warm.csv` represents one display interval. `compositeReadyMs` records texture readiness. `drawMs` through `completedMs` includes window drawing and GPU synchronization. `lastDrawMs`, `firstSelectionOffsetMs` and `lastSelectionOffsetMs` distinguish redraws and selection offsets. `totalGcPauseMsAtRequest` is cumulative process pause time and cannot establish individual frame causality. `reusedTextures` counts background reuse. `preparedTextures` counts first draws that used the prepared texture.

The probe records wall time and final playback position. Early stop or insufficient elapsed time fails the run. Complete seconds, if available, go to a separate `-partial` CSV and cannot qualify as a complete run.
