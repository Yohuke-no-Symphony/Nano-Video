# Desktop verification records

English · [简体中文](README.zh-CN.md)

## 2027-01-01 · GPU preview and hardware export

[Export startup, sustained playback and particle scrubbing](gpu-playback-startup.md) compares the new preparation and scheduling paths with `08f711a` and describes how to repeat the tests.

[GPU pipeline checks](gpu-pipeline.md) covers the native window and Worker on Apple and Intel GPUs, scrubbing, timed exports, known limits and reruns on NVIDIA and AMD hardware.

## 2026-12-30 · Rendering pipeline

[4K60 playback and GPU resource reuse](gpu-playback-reuse.md) records frame-by-frame retests of three-pass video and a 15-track project, scrubbing back and forth on the timeline, texture lifetime, material uploads and history checkpoint costs.

[Metal composition and full-quality playback](gpu-playback.md) covers the GPU texture cache, pixel comparisons across contexts and native playback measurements for three-pass 4K video and a mixed 15-track project.

## 2026-12-30 · Component inspector and full-quality playback

[Inspector and playback verification](component-inspector-playback.md) covers component cards, asset references, editor extensions, video and audio comparisons for two real timelines and native workbench tests at half quality and 4K60.

## 2026-12-30 · Clip components, five editing modes and rendering across frames

[Component verification](clip-components.md) covers a v1 project comparison, state recovery, shaders and particles, MCP edits, interactive previews and standalone export.

## 2026-12-30 · Authoring, reusable effects and local MCP

[Integrated verification](integrated-workflow.md) covers initial full quality and manual selection, editing across windows, full-size output, project compatibility and release package checks. For procedures see [timeline, music and effects](creative-editing.md) and [following inspectors, asset drops and components](inspector-and-components.md). [Local integration](../mcp.md) and [tool calls](../mcp-tools.md) provide rerun steps and error handling.

## 2026-12-29 · From media to finished video

[Authoring workflow verification](creator-workflow.md) covers duplicating and delivering standard and programmable Night Voyage, native windows in three languages, APFS exclusive storage, IDE cursor positions, real-time 1080p60 previews and timing of multipass 4K materials.

## 2026-12-29 · Unified asset project v1

The Release build on an Apple M5 Max with macOS 27.3 arm64 and .NET SDK 10.0.404 had no warnings or errors. With `NANOVIDEO_TEST_METAL=1` and `NANOVIDEO_TEST_AUDIO_DEVICE=1` enabled, 10 managed test projects passed 809 cases with 0 failures. Missing `NANOVIDEO_SPECTRUM_AUDIO` and `NANOVIDEO_SPECTRUM_FEATURES` skipped 1 full-song two-window spectrum reference comparison. Native CTest passed 5 cases.

| Subject | Result and scope |
| --- | --- |
| Project and IDE | The `.sln` and `.csproj` built for both empty projects and mixed folders. A separate test process checked automatic opening arguments for C#, HLSL and includes, Chinese characters and spaces in paths, and fallback on launch failure. Navigation in an actual Rider window remained unverified. |
| Script cache | Each of 3 separate test processes compiled 2 nodes and 1 helper file. First compilation took a median 388.545 ms. Median times across 20 cache hits per round were 0.132 to 0.136 ms. The worker reused the same DLL, PDB and analysis results. This measured only `ProjectScripts.Compile`. |
| Console | A batch input test with 36,000 messages across 360 batches checked merging, distinguishing instances, limiting history to the latest 10,000 entries and retaining current issues. |
| Desktop UI | Avalonia Headless covered multi-selection, character ranges, linking and undo. The native probe built with `-p:NanoVideoNativeCheck=true` ran `--native-project` and checked the two-column project panel, styles, console and context menus in Chinese, English and Japanese. |
| Picture and encoding | Two local timelines supplied 102 baseline frames plus the first, middle and last frames of four transitions. After deduplication, 110 frames were compared. Minimum SSIM was 0.999976 and 0.999581 respectively. Two 1-second 1080p60 exports used H.264 and HEVC respectively, both with AAC. Neither work was encoded in full. |
| HLSL and packaging | Checks covered 30 built-in transitions, compute and graphics stages, GPU and CPU fallback and [1080p and 4K multipass timings](../hlsl.md#validation-and-timing). The macOS release package passed its offline self-test. Windows x64 native libraries passed cross-compilation and linking only. Physical-machine testing was outstanding. |

The following sections record separate verification runs at earlier stages.

## NanoVideo native codecs and standalone export

The Apple M5 run on macOS 27.3 arm64 used .NET SDK 10.0.405 and bundled FFmpeg 9.1. The [Release build](../publishing.md) ran with `NANOVIDEO_TEST_VIDEOTOOLBOX`, `NANOVIDEO_TEST_AUDIO_DEVICE`, `NANOVIDEO_TEST_1080P` and `NANOVIDEO_TEST_METAL` enabled. It had 0 warnings and 0 errors. Across 10 managed projects, 507 passed, 0 failed and 3 skipped for missing local scores or full-song spectrum references. Native CTest passed 5 cases.

| Scenario | Result |
| --- | --- |
| Decoding and encoding | VideoToolbox decoded H.264 and 10-bit HEVC and hardware-encoded H.264 and HEVC. With automatic decoding on mixed footage, H.264 used VideoToolbox and the CPU decoded transparent WebM through libvpx. Output used h264_videotoolbox. Forced GPU decoding reported the unsupported alpha plane and file name and produced no video. |
| Playback | The default CoreAudio output device played zero-valued samples to check the clock, pause and resume, seeking and draining. A controllable output simulated device disconnection. |
| UI | 158 headless Avalonia tests passed. An actual macOS window switched modes in Chinese project settings, English preferences and a Japanese export dialog. |
| Release preview | The extracted ZIP launched a Metal preview. A 320 × 180, 24 fps, 0.75-second clip looped for 5 seconds, completing 120 frames. P95 over 37 seeks was 14.448 ms. Sampling excluded audio output and the full workbench. |
| Separate process | The development build, extracted ZIP and read-only mounted DMG ran from an unrelated directory. Scripts were blocked without authorization. Once approved, a project with scripts, transitions and two silent audio tracks exported 18 H.264 frames with both stereo AAC and video lasting 0.75 seconds. Force-quitting the development worker made the parent report an abnormal exit and left no final video or staging directory. |
| Signing and versioning | A release rehearsal used `rel/beta/1.2.3.1 -Force`. The ad hoc signed app passed signature verification, the manifest identified a test package and SHA-256 hashes of 418 files were checked. The release used a restricted PATH and separate working directory with no external media tool or .NET paths configured. |

A 1080p60 horizontal-bar frame-writing case wrote 600 frames per run. In one retest h264_videotoolbox took 2.462 seconds and libx264 took 3.000 seconds. A separate isolated run took 3.141 and 2.597 seconds respectively. Results vary with the runtime environment. The case lacked complex layers and scripts and cannot predict speedups on complete projects.

Windows checks on Mac covered NSIS 3.13 test installer compilation, version resources and Nano Installer configuration syntax. Windows graphics hardware, WASAPI, installation, upgrade and uninstallation remained untested. Switching real audio devices, subjective listening, Developer ID signing and Apple notarization were also unverified.

## Layered timelines and effect graphs

A Release build on an Apple silicon Mac with .NET SDK 10.0.405 had 0 warnings and 0 errors. Tests enabled Metal, VideoToolbox and 1080p, loaded the Example event score, MIDI and mixed audio file, and set `NANOVIDEO_MARCH_VARIANT=Example`. Across 10 test projects, 408 passed and 0 failed. The absence of a separate `NANOVIDEO_SUITE_FEATURES` spectrum reference file skipped 1 per-band and envelope comparison.

- 130 headless Avalonia tests covered the media library, track expansion, effect bypass, keyframes, copying transitions and dragging markers. Horizontal movements below 3 logical pixels left the marker in place.
- All 30 transition graphs, 8 templates and 8 node groups in the local release directory matched their sources byte for byte. The release application exported the second timeline of a test project directly. Two 10-second images overlapped for 2 seconds. ffprobe reported 18 seconds, 60 fps, 1,080 frames and two chapters separated at second 9.
- The same project played through the cross dissolve for 5 seconds in a 960 × 540 Metal preview window on macOS. The measurement window saw 299 completed frames at 59.8 fps on average. One remaining frame finished after sampling ended. P95 over 37 seeks was 18.309 ms. Audio output and the full workbench were excluded. Example contains user scripts and `--measure-preview` paused loading by default, so full-song preview performance was not measured.
- This run omitted retesting on physical Windows hardware and manual checks of Finder drops and speaker output.

## Multiple timelines and script projects

The .NET 10 Release build on an Apple silicon Mac had 0 warnings and 0 errors. Across 9 test projects, 277 passed, 0 failed and 5 skipped. Two GPU accuracy tests passed when Metal was enabled separately. The remaining three depended on reference audio features, MIDI and event scores without corresponding environment variables in this run. The full Avalonia headless suite passed 103 cases in each of two consecutive runs.

- File and interaction tests covered independent ranges per timeline, tab order, track references, navigation across nested subgraphs, external renames and conflicts, fallback on script errors and protection of shortcut focus.
- A macOS native window probe inspected the title area. At a logical size of 1600 × 1020, the center of the traffic-light button group differed vertically from the menu center by 0.5 pt. Headless screenshots exclude system window buttons.
- The self-contained macOS package exported two `.nvtimeline` files directly, taking seconds 2 to 6 of an 8-second calibration signal. The original excerpt was 960 × 540 and the standalone short version 540 × 960. Bundled ffprobe reported 30 fps, 120 frames, and 4 seconds each of H.264 and AAC for both. Another 24 fps case compared the range against corresponding full-video frames, decoded audio and checked chapters and the start point.
- The macOS package exported a script project containing the [glow example](../script-projects.md). Running `dotnet build` verified two local assembly references and the sources with 0 warnings and 0 errors. Positioning in external IDE windows still required testing in each editor.
- Both release archives passed integrity checks and contained three language packs, 8 templates, 8 node groups and media tools. macOS passed local code signature checks and the script worker self-test. Windows x64 passed file, architecture and runtime configuration checks without launching on Windows.

## First workbench and reference works

The first run used an Apple M5 Max, macOS 27.3 and .NET SDK 10.0.404. Commands ran from the repository root. Reference works used existing local files. The repository and release packages contained only general-purpose features, templates and node groups.

## Build and regression tests

```sh
dotnet build NanoVideo.sln -c Release
NANOVIDEO_TEST_METAL=1 NANOVIDEO_TEST_VIDEOTOOLBOX=1 NANOVIDEO_TEST_1080P=1 \
  dotnet test NanoVideo.sln -c Release --no-build
```

This run also supplied `NANOVIDEO_MARCH_SCORE`, `NANOVIDEO_SUITE_MIDI`, `NANOVIDEO_SUITE_AUDIO` and `NANOVIDEO_SUITE_FEATURES`. Conditional tests skip without local assets or hardware. See [note and spectrum effects](../music-effects.md) for current usage of grouped horizontal bars and curved light trails.

The Release build recorded 0 warnings and 0 errors. Across 9 projects, 238 cases passed, 0 failed and 0 skipped. Counts were Architecture 4, Core 9, Application 27, Media 18, Graph 20, Scripting 24, Rendering 25, Export 31 and Desktop.Ui 80. Rider reported 0 errors in the product solution.

- Headless interaction covered creating unreferenced scripts, synchronization across instances, reopening and reusing scripts after deleting instances, external file conflicts, directory changes, port edits and undo. A separate case compiled a real script project.
- The native workbench check used a 1600 × 1020 window to review the asset tree, docked panels, hierarchical node library, script creation and adding instances. The native probe used a temporary project and an independent layout.
- The macOS release generated `NanoVideo.Scripts.csproj` for a local project with 4 C# files and 1 SkSL file. It compiled successfully with .NET 10. The application rendered SkSL for verification. IDE integration tests edited files directly on disk. Interaction in a standalone Rider script project still required a full review.

```sh
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoNativeCheck=true
dotnet tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll "$PWD/artifacts/native"
```

## Native preview

The self-contained macOS package ran `nano-video --measure-preview <project.nvproj>`. Both projects used built-in nodes with user drawing scripts disabled during measurement. Each 1920 × 1080, 60 fps project played for 5 seconds in a 960 × 540 logical-pixel Metal window at 2× scale, followed by 37 seeks. The first run used a new project cache directory. The next reused it. OS file caches were retained. First-frame timing started at managed entry.

| Project | Cache | First frame | Completed in 5 s | Frame rate | Seek p95 |
| --- | --- | ---: | ---: | ---: | ---: |
| Circular spectrum and horizontal bars | First | 2490 ms | 300 / 300 | 60.0 | 11.61 ms |
| Circular spectrum and horizontal bars | Reused | 797 ms | 300 / 300 | 60.0 | 11.78 ms |
| Curved light trail stage | First | 3361 ms | 300 / 300 | 60.0 | 12.92 ms |
| Curved light trail stage | Reused | 1385 ms | 299 / 300 | 59.8 | 12.57 ms |

In the final row, frame 300 finished after the timing window. This test included evaluation, Avalonia scheduling and Skia synchronization. It excluded audio devices, mouse events and display scanout. Script workload, resolution and GPU affect actual frame rates.

## Picture and audiovisual synchronization

- Before migrating work-specific background animation, the two baseline projects exported full 1080p60 videos with 17,460 and 58,502 frames. Both were decoded for verification. Horizontal bars moved 60 pixels every 12 frames and 13,642 exported AAC audio packets were checked against the source packet by packet. The curved light trail case sampled 29 note onsets across five chapters and six instrument groups. All hit their target frames. Peak spectrum correlation had zero-frame offset at all five positions.
- After work-specific animation moved into project scripts, uncompressed images at seconds 8, 203, 395, 547 and 927 had RGB SSIM of 0.999929 to 0.999958 against their prior versions. The 4-second previews starting at those same positions totaled 1,200 frames. H.264 and AAC decoded in full. A central 2.5-second mono sample from each segment was compared with the matching original audio interval. Candidate shifts spanned ±64 samples and ±6 whole frames. The best offset was zero for all five. Verification of the scripted version covered these segments without rerendering the full work.
- The general-purpose stage regression changed the scene number and anchor with titles absent and checked pixel equality. Script integration tests confirmed delivery of two-window spectrum arrays, variant number, canvas dimensions, scene time and anchor to the drawing process.

## Release and limitations

Each archive contained 8 project templates and 8 standalone node groups. The macOS arm64 package passed local ad hoc signature verification and completed a Metal preview and two command-line example exports under a restricted PATH with no external .NET runtime. Unauthorized code was blocked. The 180-frame authorized export and 90-frame example requiring no authorization both matched their test outputs byte for byte.

The Windows x64 archive, PE architecture, runtime configuration and resources were checked. Testing on a real Windows machine, listening on system audio devices, installing on a clean machine, Developer ID signing and notarization remained outstanding. See [desktop application packaging](../publishing.md) for build instructions.
