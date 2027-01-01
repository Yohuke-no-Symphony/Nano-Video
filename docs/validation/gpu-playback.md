# Rendering pipeline and 4K preview

English · [简体中文](gpu-playback.zh-CN.md)

See [4K60 playback and GPU resource reuse](gpu-playback-reuse.md) for the subsequent native ABI 2 retest.

The Release run on 2026-12-30 used an Apple M5 Max, 128 GiB, macOS 27.3 arm64 and .NET SDK 10.0.404. The workbench used Avalonia and Skia Metal, materials ran through Vulkan / MoltenVK and VideoToolbox decoded 4K video. The baseline appears in [component inspector and playback verification](component-inspector-playback.md).

## Bottlenecks and changes

The previous window's Skia resource cache was capped at 28.125 MiB. One 3840 × 2160 BGRA image takes about 31.64 MiB. The 15-track project replayed a full image in the window callback. Over 10 minutes of warm playback, median time from first draw to GPU completion was 20.19 ms, exceeding the 16.67 ms frame budget for 60 fps. Three-pass video had a median of 4.65 ms but missed 5 consecutive audio windows starting at frame 35,223 of the original long run. Part of each frame budget had elapsed before the window began drawing.

A short test on the same 15-track project varied only the cache. Each row covers 3 seconds of warm playback. Separate medians for drawing and waiting helped locate bottlenecks.

| Limit per context, MiB | On time / 180 | Window draw, ms | GPU wait, ms |
| ---: | ---: | ---: | ---: |
| 128 | 137 | 6.39 | 10.32 |
| 256 | 165 | 4.60 | 9.38 |
| 384 | 180 | 4.36 | 6.78 |
| 512 | 179 | 2.90 | 5.40 |
| 768 | 180 | 2.49 | 4.23 |
| 1,024 | 178 | 2.91 | 4.16 |

Raising only the limit to 768 MiB produced 1,765 on-time frames in 30 seconds of warm playback. The window still showed 32 late and 3 early frames.

Full-quality playback on one Metal device now precomposites on a separate queue. The background task publishes the texture after drawing at native size and synchronizing with the GPU. The window selects a frame by the audio clock. Queue depth matched the existing prefetch depth. Completed textures require no early frame selection and remain available for redraws and mirrors. The window can still replay original commands when zooming in, when a texture is unfinished, when the device cannot be confirmed or if creation fails. Background and window timings are separate and overlap.

## Background composition cache budget

Initially the window working set reserved 24 canvases, or 759.375 MiB. Over 10 minutes, three-pass video had 35,993 on-time frames and the 15-track case had 35,961. The latter saw 34 late and 5 undrawn frames with a maximum streak of 1 miss. Background cache samples peaked near the limit at about 754 MiB. Full-quality background drawing requires more temporary textures than the scaled window, so higher custom limits were compared separately.

| Warm 15-track playback for 30 s | On time / 1,800 | Background composition P50 / P95, ms |
| --- | ---: | ---: |
| 759.375 MiB | 1,800 | 11.86 / 14.74 |
| 1,024 MiB | 1,799 | 11.90 / 15.71 |
| 1,536 MiB | 1,800 | 8.57 / 12.61 |

With a 1,536 MiB limit, the background cache sampled once per second peaked at about 1,409 MiB, equivalent to 45 canvases. Automatic mode added 3 canvases of prefetch headroom, yielding 1,518.75 MiB for 4K. Automatic growth is limited to 1/32 of the memory available to the process. For example, 16 GiB allows growth to 512 MiB. Existing higher budgets on shared contexts remain unchanged.

The custom range runs from 1 MiB to the runtime's reported available memory, rounded to MiB. The value comes from `GCMemoryInfo.TotalAvailableMemoryBytes` and can differ from instantaneous free system memory. Manual mode applies no proportional reduction. The window and background contexts allocate separately on demand. The cache limit excludes some in-flight textures, codec buffers and driver allocations. See the [rendering pipeline page in Preferences](../workbench.md).

## Quality and timing

Each scenario compared frames 0, 60, 61 and 89, then sought back to frame 60. The same recorded commands drew directly in the window with its previous cache settings and separately in a dedicated Metal context. After the producer context was destroyed, the window imported the texture. The test required the actual texture in use and compared 3840 × 2160 BGRA byte for byte. After aligning Skia texture orientation and Avalonia path rasterization options, all 82,944,000 pixels across 10 frames matched exactly.

Performance tests ran independently on a 3840 × 2160 canvas with a 1790 × 832 physical-pixel preview area. They selected full quality, followed the 60 fps timeline, disabled simplification and kept every pass. Each group opened cold and reopened warm, skipping the first second. Timing used audio position when the first window draw finished waiting for the GPU. Frame n had to land in `[n / 60, (n + 1) / 60)`. Requests, submissions, repeated redraws and frames outside the window did not count as on-time completions. This method does not directly measure physical display scanout.

The original targets remained at least 1,799 / 1,800 on time in 30 seconds and 35,964 / 36,000 in 10 minutes, at most 1 consecutive miss and no accumulating audiovisual drift.

## Long runs in automatic mode

Each scenario used a separate reviewed copy and ran cold for 30 seconds followed by 10 minutes warm. The three-pass video case retained the same 4K video source, three-pass material, MIDI and audio. The mixed scenario added feedback, nested compositions, text, scripts and a spectrum for 15 tracks in total.

| Scenario | Cold 30 s | First 30 s warm | Original 10 min | This run 10 min | Longest miss streak, original → this run |
| --- | ---: | ---: | ---: | ---: | ---: |
| Three-pass 4K video | 1,800 | 1,800 | 35,985 | 35,995 | 5 → 1 |
| 4K, 15 tracks | 1,800 | 1,800 | 20,575 | 35,995 | 24 → 1 |

| Warm scenario | Background composition P50 / P95, ms | Window draw to GPU completion P50 / P95, ms | Frame interval P95, ms | Range of median audiovisual offsets per minute, ms | Peak process working set, MiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| Three-pass 4K video | 2.28 / 4.25 | 0.97 / 1.88 | 23.12 | 7.29–7.99 | 1,409 |
| 4K, 15 tracks | 8.70 / 12.38 | 0.80 / 1.73 | 21.12 | 4.06–5.73 | 2,447 |

Three-pass video had 4 late and 1 undrawn frame. The 15-track case had 3 late and 2 undrawn frames. Each submitted 36,000 frames with no early frames, consecutive misses or observed accumulation of audiovisual drift. Peak sampled background and window cache sizes were 238 and 107 MiB for three-pass video and 1,416 and 95 MiB for 15 tracks. Working set was sampled every 100 ms and measures a different quantity from GPU memory. Both groups met this run's targets with occasional single-frame jitter. Each scenario had one automatic-budget long run on one machine. Other chips, refresh rates, multiple GPUs and full-screen 4K output were outside its scope.

## Comparing higher manual cache limits

The 15-track case ran separately at 2 GiB and 4 GiB. Concurrent development involved rebuilding and indexing, so additional samples recorded CPU use by related processes every 2 seconds. The table lists on-time counts for all cold and warm reruns of 30 seconds and 1,800 frames each. The last column is the peak combined CPU sample for compilation, indexing and test processes during both runs. One logical core corresponds to 100%.

| Manual limit | Cold | Warm | Warm background composition P50, ms | Peak CPU of other processes |
| --- | ---: | ---: | ---: | ---: |
| 2 GiB | 1,748 | 1,799 | 8.47 | Unsampled |
| 4 GiB | 1,642 | 850 | 9.57 | Unsampled |
| 2 GiB | 1,440 | 1,422 | 9.13 | 1,570% |
| 4 GiB | 1,800 | 1,474 | 9.25 | 1,547% |
| 2 GiB | 1,748 | 1,800 | 9.02 | 289% |
| 4 GiB | 1,798 | 1,800 | 8.30 | 22% |
| 2 GiB | 1,799 | 1,608 | 9.69 | 1,033% |

Both limits yielded warm runs with all 1,800 frames on time. The corresponding background cache samples peaked at about 1,361 and 1,297 MiB. High concurrency still caused stutters in succession. The variation does not establish a consistent speedup or slowdown from raising the limit. At this stage, automatic mode retained the budget that passed the long run and a prefetch depth of 3 display windows.

## Integrity and settings

This change was applied in isolation to `a12df7d` with native ABI 1. The Release build recorded 0 warnings and 0 errors. Across 11 managed projects, 1,633 tests passed with 0 failures and 0 skips, including 602 desktop UI tests. Native CTest passed 5 cases. The spectrum comparison used an independently generated double-precision FFT reference table and 24 seconds of stereo sweeps, noise and silence.

Offscreen checks compared single-pass 1080p and three-pass 4K. The full-size frames before and after preview and decoded results from two H.264 exports matched pixel for pixel. After forward playback, the 15-track project sought back to frames 60, 61 and 89 to compare history state and independent drawing. Original projects remained read-only. SHA-256 hashes of 78 original files were rechecked after verification.

Native windows in Chinese, English and Japanese applied 2,048 MiB, the machine's maximum of 131,072 MiB and automatic mode respectively. Skia reported limits of 2,147,483,648, 137,438,953,472 and 1,592,524,800 bytes. The maximum test checked setting propagation and persistence without allocating that amount. Headless regressions also covered two-window synchronization, closing without saving, changing language, boundary inputs, restoring automatic mode, reclaiming old frames and zoom fallback.

## Rerunning the checks

Follow the [README](../../README.md) to build native libraries and restore dependencies. Run the script with reviewed local project copies. Run each scenario separately, avoiding compilation and competing GPU tasks. Set `NANOVIDEO_TRUSTED_CASE` to the absolute path of the project manifest and `out` to a separate output directory for that scenario.

```sh
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release --no-restore -p:NanoVideoPlaybackProbe=true
probe=tests/NanoVideo.Desktop.Ui.Tests/bin/PlaybackProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests
"$probe" --quality-check
"$probe" --quality-menu "$out/settings"
"$probe" --trusted-case --profile
"$probe" --trusted-case --compare-cache
NANOVIDEO_PLAYBACK_EVIDENCE="$out/auto" "$probe" --trusted-case --sequential --long
NANOVIDEO_TEST_PREVIEW_CACHE_MIB=2048 NANOVIDEO_PLAYBACK_EVIDENCE="$out/manual" "$probe" --trusted-case --sequential
```

`--compare-cache` requires one Metal device and automatic caching. The probe writes frame data to CSV. `compositeReadyMs` is the completion time of composition, `compositeMs` the total duration of background drawing and synchronization, and `preparedTextureUsed` records whether the first window draw used the background texture. Check `status` for every display window. Undrawn frames remain in the denominator.
