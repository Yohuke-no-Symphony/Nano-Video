# Timeline, soundtrack and reusable effect verification

English · [简体中文](creative-editing.zh-CN.md)

The Release environment used an Apple M5 Max, macOS 27.3 arm64 and .NET SDK 10.0.404. Cases used temporary projects, standard and programmable [Night Voyage](../creator-workflow.md) projects and test-generated calibration audio. These results cover the selected cases. Whole-solution, other platform and hardware encoding checks were separate.

## Rerunning the checks

Follow the [README](../../README.md) to prepare native dependencies, FFmpeg and .NET packages. Run the following commands from the repository root. Filters match substrings of fully qualified test names. In this run 6 projects passed 272 cases with 0 failures and 0 skips.

| Project | Passed | Coverage |
| --- | ---: | --- |
| Desktop.Ui | 119 | Headless Avalonia interaction, inspector, music replacement, effect windows, history and batch editing |
| Timeline | 50 | Keyframes, editing, beat alignment, curves and drivers |
| Export | 40 | Preview sampling, mixing, reopening, export and decoded comparisons |
| Application | 39 | Properties, timeline files and effect packages |
| Graph | 20 | Graph interfaces, subgraphs and vectors |
| Core | 4 | Vector curves |

```sh
run_creative_tests() {
  project=$1
  shift
  filter=$(printf 'FullyQualifiedName~%s\n' "$@" | paste -sd '|' -)
  dotnet test "tests/NanoVideo.$project.Tests" -c Release --no-restore -m:1 -nr:false \
    -p:NuGetAudit=false --filter "$filter"
}
run_creative_tests Desktop.Ui \
  TimelineNavigationTests TimelinePanelTests TimelineKeySelectionTests TimelineWorkspaceTests \
  TimelineAudio WorkbenchMenuTests VectorInspectorTests VectorBlackboardTests \
  PreviewEditTests LayerEditingTests MusicReplacementWindowTests MusicEditorTests \
  LayerEffectWindowTests LayerEffectHistoryTests SubgraphEditorTests BatchIsolationTests \
  BatchHistoryTests BlackboardTests
run_creative_tests Timeline \
  BeatFollowTests KeyframeBatchTests EffectInputsTests TimelineEditTests \
  VectorTimelineTests PropertyFrameTests DriverBakeTests TimelineEngineTests \
  ClipSlicingTests ClipTransferTests
run_creative_tests Export \
  MusicReplacement MusicSignalsTests MusicDriverPipelineTests TimelineRangeTests \
  NightVoyageRenderTests LayerEffectTests LayerEffectInstanceTests EffectDefaultTests \
  GraphInputReferenceTests AssetPackageExportTests BlackboardPipelineTests
run_creative_tests Application \
  AssetPackageTests CompositionPropertyTests TimelineFilesTests
run_creative_tests Graph \
  EffectGraphTests GraphBlackboardTests SubgraphTests VectorGraphTests
run_creative_tests Core \
  VectorCurveTests
```

### Native and headless windows

[TimelineGestureProbe](../../tests/NanoVideo.Desktop.Ui.Tests/TimelineGestureProbe.cs) uses only separate windows and temporary projects. It performs gestures through Avalonia pointer events, loads real previews in the window and captures images with `RenderTargetBitmap`. Native windows ran at 2× scale and headless windows at 1×. Screenshots used logical dimensions. Assertions passed in both modes. The run did not repeat each operation with a physical mouse or retest on Windows.

```sh
ui=tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:2 -nr:false -p:NanoVideoTimelineProbe=true
probe="$ui/bin/TimelineProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll"
out=$(mktemp -d)
dotnet "$probe" "$out/headless" --headless
dotnet "$probe" "$out/native" --native
```

Native windows require an available display. Two startup attempts reported `RenderTimer` error `-6661` during `Avalonia.Native` initialization before the tests started. Keeping the display awake briefly with `caffeinate -du -t 45 dotnet "$probe" "$out/native" --native` let the rerun pass. Both modes produced `clips.png`, `keys.png`, `move.png`, `chapter-conflict.png`, `replace-music.png`, `extract-effect.png` and `new-effect.png`. The probe closed the windows when finished.

## Review steps and observed results

### C2 Main timeline gestures

1. Pause at 10 seconds. Start a marquee in the empty area below the last track and drag up and left over video and audio. Releasing selects two clips. Clicking an empty part of a standard track at 20 seconds clears selection and keeps the playhead at 10 seconds. An empty track can receive a paste.
2. Press on the time ruler at 11 seconds, move into the track area at 15 seconds and release at 12 seconds. The recording showed 11 → 15 → 12 seconds with one start and one end. The marker row, overview, property rows and empty track space do not start playhead drags.
3. [TimelineNavigationTests](../../tests/NanoVideo.Desktop.Ui.Tests/TimelineNavigationTests.cs) also cover cancellation, loss of pointer capture, switching documents and interaction during playback. A marquee preserves playback position. Keyboard paste uses the playhead and context-menu paste uses pointer position.

### C3 Keyframes and curves

Expand position and scale, select two keys across rows with a marquee and drag right by one second. The drag commits nothing until release, which commits once and keeps both keys selected. The first key moves from local second 2 to 3 and the playhead stays at 10 seconds. [KeyframeBatchTests](../../tests/NanoVideo.Timeline.Tests/KeyframeBatchTests.cs) check shared time and independent curves for two components. A locked group, stale target, out-of-range position or occupied time cancels the whole move.

[BatchIsolationTests](../../tests/NanoVideo.Desktop.Ui.Tests/BatchIsolationTests.cs) also verify that three previews produce one manual history entry. A subsequent batch edits two text clips. Undoing the text batch preserves the new key time and the next undo restores the original time. Redo twice restores both results. Reattaching the same project, a callback throwing after mutating arrays or dictionaries directly, and a batch touching child tracks in a locked group never published invalid results.

### C7 Replacing music

Choose Replace Music on a 24-second soundtrack and replace it with seconds 60 through 84 from another audio file. Initially select no beat-follow targets and verify that the soundtrack clip ID, duration, picture edits and chapter times remain unchanged. Select only some inputs that share a controller. Followers read the new soundtrack track and other inputs keep reading the original file. A source that is too short blocks confirmation. Cancelling after switching sources leaves the project untouched.

[MusicReplacementRangeTests](../../tests/NanoVideo.Export.Tests/MusicReplacementRangeTests.cs) placed two impulses at 60.25 and 62 seconds in an 85-second, 48 kHz calibration file. After saving and reopening, timeline second 2 mapped to source second 62. Compared with playing seconds 60 to 84 from the entire source file, driver values and selected pixels matched at frames 0, 6, 12 and 48 at 24 fps. The first three seconds of stereo mix matched sample by sample. In the exported MP4, chapter two started at 0.25 seconds and the first decoded audio sample over threshold fell within two samples of sample 12,000.

### C8 Choosing beat-follow targets for a music change

In Night Voyage, select “Moonrise” at 8 seconds and choose Follow Beats When Replacing Music. Change 120 BPM to 96 BPM with the first beat at zero in both. The preview points to 10 seconds, where “Night Wind” already exists. The whole move is rejected. Explicitly selecting Replace Music Only changes the soundtrack while retaining times. Removing the conflicting chapter in a separate copy lets “Moonrise” move to 10 seconds while the work remains 24 seconds long. Both standard and programmable versions checked other timelines, the soundtrack source, undo, redo, saving and reopening.

[BeatFollowTests](../../tests/NanoVideo.Timeline.Tests/BeatFollowTests.cs) added a title starting at 4 seconds and a key at local 0.4 seconds to beat following, selecting the same target repeatedly. The title moved to 5 seconds. The specified key landed at global 5.5 and local 0.5 seconds. The unselected key stayed at local 0.8 seconds. Other checks covered effect starts, irregular beats, source in-points, audio track offsets and playback rates. Insufficient beat coverage, low confidence, same-track overlap, invalid transitions, locked tracks and key conflicts left other objects unmoved.

### C10 Public parameters and instances

1. Apply the same starlight effect to stardust and the intro precomposition. Changing the `gain` default from 0.38 to 0.7 updates both instances. Override only the intro to 0.25, then restore the graph default to 0.38. The intro remains at 0.25. Restoring inheritance returns both to 0.38 and the picture matches the baseline pixel for pixel. Having only the intro follow a new song preserves the original instance and shared precomposition.
2. [EffectInputsTests](../../tests/NanoVideo.Timeline.Tests/EffectInputsTests.cs) distinguish inheriting a base value, disconnecting a driver, removing keyframes and performing a full reset. Headless checks additionally cover explicitly disconnecting media and restoring the graph default. Wrong media types, missing sources and invalid additional sources cannot be attached. Both precomposition fields and property evaluation use the filter's actual default of 0.86.
3. [EffectDefaultTests](../../tests/NanoVideo.Export.Tests/EffectDefaultTests.cs) and [GraphInputReferenceTests](../../tests/NanoVideo.Export.Tests/GraphInputReferenceTests.cs) change input names and order and verify that instances still follow their original IDs. Removing an input in use lists its references. Rebinding to a compatible port and deleting again checks drivers, bakes and parameter addresses. Rebinding across timelines retains a 0.27 precomposition instance override. Locking the outer track cancels the entire operation.

### C11 Extracting from a layer and creating from scratch

The test used programmable Night Voyage. Right-click the stardust layer and extract components, drivers, the star trail filter and starlight material, keeping position keyframes. With default linking, the original clip retains only one outer instance and each processing step runs once. Save Effect Only preserves all steps in the original clip. The project menu and node toolbar also open the same editor window. Cancellation creates no file or history. Confirming a blank pass-through graph creates a project file with zero instances in the instance list.

To assemble from scratch, route RMS to the component's `energy`, set the input limit to 0.029, attack to 24 ms and decay to 350 ms. Multiply opacity by `light` and enable the filter and material in sequence. Set `gain` to 0.38 and confirm the other values at 0.86 and 0.76. [LayerEffectWindowTests](../../tests/NanoVideo.Desktop.Ui.Tests/LayerEffectWindowTests.cs) compared frames 0, 90, 239 and 719 of the assembled and extracted versions. Every pixel matched. The effect definition excludes IDs of the audition layer, source layer, test image and original music controller.

[LayerEffectTests](../../tests/NanoVideo.Export.Tests/LayerEffectTests.cs) compared the original project against the reopened project after extraction and linking at 1920 × 1080 and 30 fps. Frames 0, 30, 45, 90, 239, 240 and 719 matched pixel for pixel. CPU encoding exported four frame ranges `[0, 6)`, `[44, 47)`, `[239, 242)` and `[717, 720)`. The test checked file frame counts and used FFmpeg `framecrc` to compare decoded audio and video. All four comparisons matched. This sampled 15 frames per version without exporting the entire work frame by frame.

[LayerEffectInstanceTests](../../tests/NanoVideo.Export.Tests/LayerEffectInstanceTests.cs) restricted the effect to local seconds 1 through 3 of a clip and checked property frames and direct curve samples before, at and inside the interval and at and after its end. Original values were restored at second 3. Repeated expansion added no second processing chain. Runtime intervals and expansion markers stayed out of the project. Duplicate ports, invalid targets and recursive references were rejected before writing.

[LayerEffectHistoryTests](../../tests/NanoVideo.Desktop.Ui.Tests/LayerEffectHistoryTests.cs) first linked an effect in work A, then placed an instance in B. Undoing creation was rejected while B referenced the effect. Undoing the operation in B permitted undo of the project operation. Redo in order restored the same IDs. Additional checks covered preserving unsaved drafts, explicit saving after switching timelines, two cycles of undo and redo, and protecting external files at the same path. An old creation dialog could not commit even after reopening the same project file.
