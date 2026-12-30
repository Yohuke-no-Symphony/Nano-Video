# Integrated verification of authoring, projects and MCP

English · [简体中文](integrated-workflow.zh-CN.md)

The Release build was tested on 2026-12-30 with an Apple M5 Max, macOS 27.3 arm64 and .NET SDK 10.0.404. The main project and user client settings were untouched. Tests used separate directories for projects, permissions, client configuration and file conflicts. This page records desktop interaction, SDK requests, decoded output and local packaging separately. Phase IDs correspond to the implementation plan for that run.

> These results describe the 2026-12-30 build. Current projects use `.nvpackage` asset packages and import all media into `Assets/`. The historical effect package format, external media links and the command for collecting linked files have been removed.

## Verification entry points

| Phase | Key checks | Rerun references |
| --- | --- | --- |
| C1 | Full quality on first use, manual quality switching, persistence across windows and restarts, preserving settings on write failure, full-size output | [Quality tests](../../Tests/NanoVideo.Desktop.Ui.Tests/AdaptivePreviewTests.cs), measurements below |
| C2, C3 | Seeking only from the ruler, clearing or marquee selection on empty space, one commit for moving keys across rows, independent X/Y curves | [Timeline and animation](creative-editing.md) |
| C4, C6 | Following and pinned inspectors, no persistent type labels, collapsible sections, accepted and rejected hover, style linking and reverting, video textures | [Inspector and drag and drop](inspector-and-components.md) |
| C5 | Shared validation for manual edits, editor tools and MCP, isolated preflight copies, separate checks for sessions, revisions and two kinds of history | [Batch isolation](../../Tests/NanoVideo.Desktop.Ui.Tests/BatchIsolationTests.cs), [history](../../Tests/NanoVideo.Desktop.Ui.Tests/BatchHistoryTests.cs) |
| C7, C8 | Retaining edits by default when replacing a song, ranges, beat correction, chapters, targeted beat alignment and conflict recovery | [Music workflow](creative-editing.md) |
| C9 | Component declarations, compilation fallback, per-frame diagnostics, revoking permission, script and material evaluation in a worker | [Components and permission](inspector-and-components.md) |
| C10, C11 | Creating from scratch or extracting and linking in place, restoring public parameter defaults, preserving overrides and existing keys, comparing rendered images before and after extraction | [Effect definitions and extraction](creative-editing.md) |
| C12 | Cross-project import, dependency remapping, independent overrides and snapshot exports in landscape and portrait | [Asset package tests](../../Tests/NanoVideo.Application.Tests/Library/AssetPackageTests.cs), [export tests](../../Tests/NanoVideo.Export.Tests/AssetPackageExportTests.cs) |
| M1, M2 | Welcome page as first window, opening, replacing, closing, cancellation, concurrent window closure and quitting | [Startup and closing](../../Tests/NanoVideo.Desktop.Ui.Tests/DesktopStartupTests.cs) |
| M3, M4, M5 | Local service, registration, revocation, cross-process session discovery, queries and expired requests | [Client integration](../mcp.md), [SDK round trips](../../Tests/NanoVideo.Desktop.Ui.Tests/McpDesktopRoundTripTests.cs) |
| M6, M7 | Batch edits of clips, properties, components, graphs and keyframes, undo at the history head, validation of unknown arguments | [Call examples and operation list](../mcp-tools.md) |
| M8 | Media copying, external linking, relinking, collecting, duplicating timelines, external changes, failure recovery and cancellation | [File operations](../../Tests/NanoVideo.Desktop.Ui.Tests/McpFileTests.cs), [interrupted writes](../../Tests/NanoVideo.Application.Tests/ProjectWritePlanTests.cs) |
| M9, M10 | Full-size output, versions, races over destination paths, revocation, cancellation, release packaging and handoff between projects | [Output safety](../../Tests/NanoVideo.Desktop.Ui.Tests/McpOutputSafetyTests.cs), [Night Voyage integration](../../Tests/NanoVideo.Desktop.Ui.Tests/McpNightVoyageTests.cs) |

## From project to final video

- The project I/O module built from `56f867a` produced a blank project, a programmable Night Voyage project, a personal template, a node group and a retained version. Opening them read-only in the newer build preserved file contents and IDs. Inserting the older node group, creating from the earlier template, duplicating the work, renaming and reopening preserved 4 timelines, 1 graph, 3 scripts, 7 media assets, the original resource IDs and 18 `.meta` files. The retained version passed verification. Restoring the pre-upgrade backup to the original temporary location let the earlier program open and verify the original version. An item-by-item directory comparison found no differences.
- At the time of that change, the full local history had no reachable `rel/beta/*` or `rel/stable/*` tags. The build continued to write project format v1, using optional fields for new data such as effect definitions. The check established that this build could read those older projects. Earlier software could not execute the newer definitions. Rollback used the original backup to avoid overwriting updated files with the old program.
- The [Night Voyage integration test](../../Tests/NanoVideo.Desktop.Ui.Tests/McpNightVoyageTests.cs) extracted an effect from the stardust layer, retaining the texture and position keys set in the desktop editor. The client attached the effect to the outer title of the active work, bound a controller and texture and adjusted two amplitudes. Locking the second target failed the whole batch. After unlocking, the test checked the actual state at preflight, commit and undo. Undo preserved manual keys, manual textures and existing links. After replacing the soundtrack, redoing, saving, reopening and freezing twice, playback of the first version matched and the second showed visual differences. The shared intro, another work and project B remained unchanged.
- The test imported an effect package into a second project with matching object names, removed the source project and exported 6 frames each at 1920 × 1080 and 1080 × 1920 through a separate process. A local override changed the portrait result and preserved the landscape value. A PNG from the same snapshot matched the raw frame byte for byte. Decoded MP4 frames were compared with the corresponding version. Replacing HLSL and textures between the two freezes preserved each job's own inputs.
- [Output tests](../../Tests/NanoVideo.Desktop.Ui.Tests/McpOutputTests.cs) at 30000/1001 fps compared PNG images and first, middle and last frames of CPU H.264 exports at full and 1/4 playback quality. Native dimensions, frame counts, timing and images matched. Claiming the destination after queuing, revoking permission, closing A or cancelling A neither overwrote an existing output nor interrupted B.

## Build and regression tests

```sh
NANOVIDEO_TEST_AUDIO_DEVICE=1 NANOVIDEO_TEST_METAL=1 \
NANOVIDEO_TEST_1080P=1 NANOVIDEO_TEST_VIDEOTOOLBOX=1 \
NANOVIDEO_SPECTRUM_AUDIO="$signal" NANOVIDEO_SPECTRUM_FEATURES="$features" \
pwsh -NoProfile -File ./scripts/build.ps1 -Configuration Release
pwsh -NoProfile -File ./Tests/Build/Build.Tests.ps1
```

This run used an independent C++ double-precision FFT reference, spot-checked at 112 points with direct DFT. The `signal` variable pointed to a 24-second, 48 kHz PCM16 stereo calibration signal with broadband noise and opposite sweep directions across channels and silence from 10 to 10.5 seconds. The `features` variable held independently computed 8192- and 2048-point Hann window results at 60 fps, each frame containing 96 bands followed by 4 envelopes in little-endian float32. Across 1,440 frames and 144,000 values, RMS error was `1.30e-8` and maximum error `5.96e-8`. The reference table and audio lived only in a temporary directory. The full-song comparison is skipped without these variables.

On the first fully passing run, 5 native CTest cases passed, and 11 managed test projects passed 1,379 cases with 0 failures and 0 skips. The build recorded 0 warnings and 0 errors. Focused tests on individual topic pages overlap with the results below.

| Architecture | Core | Desktop.Ui | Graph | Rendering | Scripting | Application | Media | Export | Timeline | Mcp |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 12 | 25 | 513 | 66 | 81 | 105 | 207 | 74 | 215 | 77 | 4 |

### Regression when saving a variant

Switching the Night Voyage integration check from direct calls to an HTTP client invoking `project_save` revealed a failure. The new revision created by automatically synchronizing the portrait variant was rejected as a competing write. The save entry point checks the client's starting revision. Before staging and committing files, the controller checks the post-sync revision, active project, drafts and external changes. The receipt uses the revision actually saved. A [regression test](../../Tests/NanoVideo.Desktop.Ui.Tests/McpProjectLifecycleTests.cs) checks that synchronization adds one history entry, the synchronized frame rate survives reopening, replaying the same request returns its original receipt and a new request with the old revision still fails.

After the fix, the Release solution rebuilt with 0 warnings and 0 errors. All 5 CTest cases and the packaging script tests passed. The restricted environment pointed `NANOVIDEO_PREFERENCES_DIRECTORY` at a writable temporary directory for script caches and debug symbols. The desktop ran 512 cases in process and an in-process xUnit runner passed 852 in the remaining modules. In total, 1,364 passed, 10 requiring Metal or a physical audio device were skipped and 6 requiring loopback ports were excluded. A temporary MCP SDK client and server also reran Night Voyage over bidirectional in-memory streams, including save, reopen and three render requests. That run covered request and response serialization. HTTP listening, client registration and authorization were outside its scope. The release client results below came from a separate native run.

## Playback quality and timing

The [same-machine sample](creator-workflow.md) ran in a native 2× macOS window with Metal and a silent PCM output device. The quality menu showed all options in narrow and wide windows across three languages and initially selected full quality. Locking full, 1/2 and 1/4 yielded playback at 1920 × 1080, 960 × 540 and 480 × 270 respectively. Pausing always restored the original dimensions. Adaptive behavior required selecting Auto. A preferences write failure left the other windows and saved value unchanged.

[Accuracy checks](../../Tests/NanoVideo.Desktop.Ui.Tests/PlaybackProbe.Quality.cs) covered scaling, restoration and multiple passes at 1080p and 4K. The test compared raw frames pixel by pixel before and after preview, then compared decoded CPU H.264 frames. The decoded comparison covered 62,208,000 pixels with 0 differences. Source time error was 0. The 1080p single-pass case rendered at 1/4, while the 4K three-pass case required native dimensions. For 20 offscreen frames each, P95 was 7.80 and 20.62 ms respectively. The 4K result exceeded the frame budget for 60 fps. This short run did not cover sustained playback.

The [native playback probe](../../Tests/NanoVideo.Desktop.Ui.Tests/PlaybackProbe.cs) opened the same project twice per process for cold and warm measurements. Each run performed 37 seeks followed by 30 seconds of playback targeting 1,800 frames. Drawn counts include distinct frames completed after GPU synchronization. An on-time frame completed while the audio clock was in its interval. Physical display output was not measured. Offset is the audio clock minus the frame start. Working set was sampled every 100 ms. Export timings are separate, with dashes indicating runs without an export. Times are in ms except the last column, which uses seconds. The baseline build used `56f867a` with only the probe quality setting specified.

| Quality and run | First frame | Drawn | On time | Seek P50 / P95 | Offset P95 | Peak MiB | Export s |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Full 1 cold | 887.2 | 1797 | 1765 | 19.8 / 28.0 | 13.4 | 548 | 9.62 |
| Full 1 warm | 172.5 | 1800 | 1800 | 19.9 / 20.7 | 13.3 | 548 | 8.69 |
| Full 2 cold | 879.6 | 1800 | 1800 | 19.8 / 25.4 | 12.3 | 519 | 8.85 |
| Full 2 warm | 181.1 | 1800 | 1800 | 19.9 / 20.7 | 12.0 | 517 | 8.74 |
| 1/2 ① cold | 899.2 | 1800 | 1799 | 19.9 / 26.2 | 12.8 | 471 | — |
| 1/2 ① warm | 320.8 | 1776 | 1689 | 19.9 / 20.9 | 13.5 | 486 | — |
| 1/2 ② cold | 1099.4 | 1799 | 1795 | 19.8 / 22.7 | 13.2 | 464 | — |
| 1/2 ② warm | 332.9 | 1765 | 1667 | 19.8 / 21.6 | 14.2 | 482 | — |
| 1/4 ① cold | 936.3 | 1741 | 1737 | 19.8 / 21.9 | 12.8 | 461 | — |
| 1/4 ① warm | 329.4 | 1800 | 1800 | 19.9 / 21.3 | 13.2 | 473 | — |
| 1/4 ② cold | 1386.0 | 1732 | 1703 | 19.6 / 33.1 | 12.3 | 469 | — |
| 1/4 ② warm | 437.5 | 1800 | 1800 | 19.9 / 21.2 | 11.6 | 495 | — |
| 1/2 with export cold | 975.1 | 1794 | 1777 | 19.7 / 30.0 | 13.0 | 457 | 13.65 |
| 1/2 with export warm | 407.4 | 1702 | 1581 | 210.8 / 249.8 | 14.3 | 494 | 14.37 |
| Baseline 1/2 cold | 6226.8 | 1785 | 1735 | 19.7 / 21.0 | 12.1 | 469 | — |
| Baseline 1/2 warm | 317.2 | 1796 | 1785 | 19.8 / 20.7 | 13.5 | 519 | — |
| Baseline 1/4 cold | 1031.1 | 1793 | 1766 | 19.9 / 28.8 | 12.9 | 456 | — |
| Baseline 1/4 warm | 337.0 | 1764 | 1663 | 19.9 / 21.1 | 13.9 | 476 | — |

The [original verification record](creator-workflow.md) set targets of at least 1,782 on-time frames per warm run and seek P95 at most 150 ms on this machine. Both warm runs at full and 1/4 passed. Fixed quality never dropped automatically. Both cold 1/4 runs showed substantial delays. The first two warm runs at 1/2 achieved 1,689 and 1,667 on-time frames. A warm run with export achieved 1,581 and seek P95 of 249.78 ms. The host's one-minute load average was about 28 at the end of that run. The older build also missed the target at 1/4. These data cannot separate scheduling, compositor callback and rendering costs. The 1/2 setting did not establish a consistent pass.

## Release packaging and clients

- The [packaging guide](../publishing.md) was used to create a standalone macOS arm64 development package locally. Checks covered the executable, MCP service, built-in skill, third-party notices, signature and archive manifest. The build used ad hoc signing and had no Developer ID signature or notarization.
- The [release integration check](../mcp.md) opened a native window with an isolated configuration and installed temporary Claude Code settings and a skill through the settings UI. Codex CLI 0.180.0 ran `mcp list --json` to inspect the HTTP endpoint, then `mcpServerStatus/list` through `app-server` discovered 37 tools. A separate .NET MCP SDK client sent the editing requests. No model turn or actual Claude client started. User client settings were untouched.
- With both windows open and B focused, the client targeted A for a title edit. Checks covered cancelling missing-media recovery, relinking, rejecting a stale revision, matching receipts on replay, preserving manual keyframes, undo and redo. After saving and reopening, the old session could no longer write. At 1/4, output included a full-size 1920 × 1080 PNG and a 60-frame MP4 whose decoded first and last frames differed. Existing destinations were preserved and cancellation left no partial files. Closing the last project left only the welcome page. Revocation returned HTTP 401 and exiting released the listening port.
- The [long video check](../../Tests/NanoVideo.Export.Tests/NightVoyageRenderTests.cs) invoked the release desktop program and the development build separately. Standard and programmable Night Voyage, the retained portrait version and Before the Rain Stops each ran for 24 seconds at 30 fps, totaling 720 frames apiece. The test verified dimensions, audio tracks and 12 chapters for each. Decoded video and audio hashes matched the corresponding development build.
- The Windows installer script compiled a mock payload with Chinese paths under NSIS 3.13. NanoInstaller checked 7 test payloads with an isolated CLI. Removing either MCP or the skill reported NS302. Native Windows x64 installation, upgrade, uninstallation and audiovisual checks were outstanding, as were Linux native windows. The macOS texture check delivered Avalonia drag events to a real window. Physical mouse dragging, cross-window drops and attaching Rider to a real breakpoint remain unverified.
