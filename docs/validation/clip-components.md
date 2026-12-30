# Clip components, five editing modes and rendering across frames

English · [简体中文](clip-components.zh-CN.md)

The Release build was tested on 2026-12-30 with macOS 27.3 arm64 and .NET SDK 10.0.404 against `7c8629f`. The project, preferences, script approvals and test assets used isolated directories. See the [component guide](../components.md) for usage and the [rendering pipeline](../rendering.md) for draw order.

## Build and tests

The Release build passed with 0 warnings and 0 errors. The restricted environment used the local NuGet cache with online auditing disabled during restore and Avalonia usage reporting disabled during the build. VSTest could not establish local communication, so xUnit v2 assemblies ran in process and the desktop project ran its v3 executable directly. Of 1,511 cases, 1,490 passed, 14 were skipped and 7 failed due to local port permissions.

| Test projects | Passed | Skipped | Failed |
| --- | ---: | ---: | ---: |
| Architecture, Core, Timeline, Application | 350 | 0 | 0 |
| Graph, Scripting | 187 | 0 | 0 |
| Rendering | 85 | 10 | 0 |
| Media | 70 | 4 | 0 |
| Export | 260 | 0 | 0 |
| Desktop.Ui | 538 | 0 | 3 |
| Mcp | 0 | 0 | 4 |

Run these commands from the repository root on a machine that allows local listeners. Metal cases require access to a compatible device.

```sh
dotnet build NanoVideo.sln -c Release
dotnet test NanoVideo.sln -c Release --no-build
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build
```

## Components and editor

- The [component stack](../../Tests/NanoVideo.Core.Tests/ClipComponentStackTests.cs) and [timeline operations](../../Tests/NanoVideo.Timeline.Tests/ClipComponentTests.cs) tests covered required transforms, mutually exclusive primary content, disabling components, empty clips, dependencies and transition placement. The [primary content inspector](../../Tests/NanoVideo.Desktop.Ui.Tests/PrimaryContentInspectorTests.cs) and [short media export](../../Tests/NanoVideo.Export.Tests/ShortSourceTests.cs) tests checked replacement, retention and recovery of instance data, holding the last video frame and ending the original audio.
- The [component inspector](../../Tests/NanoVideo.Desktop.Ui.Tests/ClipComponentInspectorTests.cs), [particle assets](../../Tests/NanoVideo.Desktop.Ui.Tests/VfxAssetTests.cs) and [graph modes](../../Tests/NanoVideo.Desktop.Ui.Tests/GraphModeTests.cs) tests checked empty slots, drag and drop, selection, creation, copying built-in graphs and filtering nodes by stage. Headless + Skia produced five 1600 × 1020 screenshots for review covering whole-layer and per-character animation, an empty graph slot, particle parameters, a particle graph and a shader graph.
- [MCP component operations](../../Tests/NanoVideo.Desktop.Ui.Tests/McpComponentStackTests.cs), [graph mode discovery](../../Tests/NanoVideo.Desktop.Ui.Tests/McpGraphModeTests.cs) and [direct requests](../../Tests/NanoVideo.Desktop.Ui.Tests/McpComponentClientTests.cs) covered instance edits, batch preflight, locked tracks, stale revisions, undo and a full-size 160 × 90 PNG. See [MCP tools](../mcp-tools.md) for the list of operations.
- Four `McpBrokerTests` cases and three desktop SDK cases hit `SocketException: Permission denied` when `TcpListener.Start` requested a local port. Direct desktop service requests passed. SDK connection, discovery and round trips still required a rerun. The native window probe reported `Avalonia.Native was not able to start the RenderTimer. Native error code is: -6661` at startup, leaving native interaction unverified in this run.

Give each probe its own empty output directory. Both `--native-stack` and `--native-cards` require a graphical session. The latter checks component titles in three languages, mask movement, material slot navigation, narrow layouts, shared shader previews and undo/redo after switching.

```sh
dotnet build Tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoNativeCheck=true
probe=Tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll
dotnet "$probe" "$PWD/artifacts/stack-headless" --headless-stack
dotnet "$probe" "$PWD/artifacts/stack-native" --native-stack
dotnet "$probe" "$PWD/artifacts/cards-native" --native-cards
```

## History, seeking and export

| Area | Verification |
| --- | --- |
| Compatibility | Both builds opened the same v1 project at 640 × 360, 30 fps for 5.5 seconds, with two video instances, a 0.5-second dissolve, a nested title and stereo source audio. Tests ran with mute on and off. H.264 exports matched frame for frame after decoding with `ffmpeg -f framemd5`, 165 frames per run. AAC decoded to 48 kHz stereo S16LE, with all 1,056,000 bytes identical in each comparison. SHA-256 hashes of the project manifest, both timelines and the metadata remained unchanged. |
| Scripts and sessions | [Stateful components](../../Tests/NanoVideo.Export.Tests/StatefulComponentPipelineTests.cs) and [session shutdown](../../Tests/NanoVideo.Export.Tests/RenderSessionTests.cs) covered forward playback, backward scrubbing, recompilation, nested instances, worker restarts, stale draw requests and resource disposal timing. |
| Shaders | [Meshes](../../Tests/NanoVideo.Rendering.Tests/HlslMeshTests.cs), [feedback textures and buffers](../../Tests/NanoVideo.Rendering.Tests/HlslHistoryTests.cs) and [standalone exports](../../Tests/NanoVideo.Export.Tests/ShaderGraphPipelineTests.cs) ran on software Vulkan. The first seek to a draw command using a material with history was compared against playback from the beginning and a standalone worker to catch cases where the first request evaluated only the target frame. |
| Shader video | The same shader graph with a feedback texture and gain curve ran as a standalone component and as a content material. Both produced 16 × 16 MP4 files at 4 fps for 3 seconds. All 12 decoded frame checksums matched. The 8 RGB frames exported from the 1-second mark matched the corresponding full export byte for byte. Restarting animation changed the blue channel at the center of the first frame from 39 to 8, consistent with restarting accumulation. |
| Particles and events | [Simulation](../../Tests/NanoVideo.Graph.Tests/VfxSimulationTests.cs) and [particle pipeline](../../Tests/NanoVideo.Export.Tests/VfxPipelineTests.cs) tests checked force fields, collisions, trails, seeking and recovery. Both 30 fps and 24000/1001 fps ran a 120 Hz simulation. Comparing particle counts from script and native marker triggers caught repeated consumption of an event within a video frame. |
| Preview accuracy | [Interactive preview](../../Tests/NanoVideo.Desktop.Ui.Tests/VfxPreviewInteractionTests.cs) and [quality settings](../../Tests/NanoVideo.Desktop.Ui.Tests/AdaptivePreviewTests.cs) covered defaults, playback, dragging and stopping. The exact frame after stopping was checked against the standalone worker output. |
| Reopening a project | Two animated titles used snow and stardust respectively, with movement, per-character animation, beat emission and transitions at cuts. The project files and assets were archived, extracted into a fresh directory and exported again. All 240 decoded frame checksums matched between the two 1280 × 720, 30 fps, 8-second outputs. |

Native media CTest passed 5 cases in each of Debug and Release. A separate Metal run passed `VfxRendererTests.HardwareInstancingMatchesSkia` and was excluded from the totals above. History texture and buffer recovery on physical GPUs, device loss and Windows drivers still needed verification.

## Preview measurements

Avalonia Headless + Skia ran CPU previews of a 640 × 360, 30 fps project in a 960 × 540 viewport. Each configuration ran three times, with 5 seconds of playback and 37 seeks per run. Timings are medians of each run's percentiles in milliseconds. Dropped frames are totals across the three runs out of 450 frames. The baseline lacked playback latency percentiles.

| Scenario | Playback P50 | Playback P95 | Seek P50 | Seek P95 | Dropped |
| --- | ---: | ---: | ---: | ---: | ---: |
| Baseline, no particles | — | — | 23.962 | 26.168 | 16 |
| Tested build, no particles | 13.213 | 25.604 | 25.213 | 29.167 | 3 |
| Tested build, three particle systems, exact preview | 15.138 | 27.063 | 23.146 | 26.931 | 1 |
| Tested build, three particle systems, simplified preview | 13.449 | 25.653 | 22.144 | 25.899 | 1 |

The three systems were snow, fireflies and stardust. The project also included video dissolves and animated title positions. In this sample, simplified preview reduced playback P95 by about 5.2%, with 1 dropped frame in each mode. Without particles, seek P95 rose by 2.999 ms over the baseline. The measurements exclude audio devices and full workbench overhead and do not predict performance at higher resolutions or on different hardware.

Four further runs on the final build alternated the order of the builds and preview modes. Without particles, median seek P95 was 25.426 ms for the baseline and 25.992 ms for the tested build, narrowing the gap to 0.566 ms. With particles, exact and simplified preview respectively measured 26.778 and 25.710 ms playback P95, 27.113 and 25.326 ms seek P95, and 6 and 5 dropped frames out of 600. All eight pixel sample checksums after stopping matched between modes. Simplified preview reached 36.422 ms seek P95 in the first run, indicating variability in individual seeks.

On a native desktop, run `NanoVideo.Desktop --measure-preview <project.nvproj>` and `NanoVideo.Desktop --measure-preview <project.nvproj> --simplified` with the same project. Record the backend, preview dimensions and project cache state. Verify the exact frame once interaction stops.
