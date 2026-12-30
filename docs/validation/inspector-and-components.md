# Inspector, asset references and component verification

English · [简体中文](inspector-and-components.zh-CN.md)

This run used a development checkout based on `56f867a`, an Apple M5 Max, macOS 27.3 arm64 and .NET SDK 10.0.404. The tests created project files, media and scripts in temporary directories. Regression tests ran in Debug. Standalone window and headless screenshot probes ran in Release. The counts below cover only the specified cases.

| Area | Result | Checks |
| --- | --- | --- |
| Workbench and editor | 147 passed | File selection, pinned inspectors, collapsible sections, dropping references, undo/redo, script diagnostics, external file synchronization and revoking permission |
| Script worker | 105 passed | Static ports, instance preparation and disposal, locating instances from logs, out-of-order evaluation and crash recovery |
| Rendering and export | 50 passed | Component inputs and outputs, graphs and materials, video textures, precomposition fonts and MP4 export through a worker |
| Inspector-specific checks | 22 native screenshots | 4 each in Simplified Chinese, English and Japanese, 1 of component debugging and 9 of files, texture hover and pinned windows |
| Workbench comparison | 8 runs passed | 4 scenarios in each of native and headless environments, yielding 56 screenshots per environment |

## Reviewing interactions and output

1. [Selection and pinning](../../Tests/NanoVideo.Desktop.Ui.Tests/UnifiedInspectorTests.cs). Click project files or move the selection with the keyboard and confirm the inspector displays the selected file. Starting a drag retains the previous target. Pin several text instances and verify that they edit independently and the corresponding panel returns after undoing deletion. Automatic and manual render order remain distinguishable even when the numbers coincide.
2. [Reference fields](../../Tests/NanoVideo.Desktop.Ui.Tests/ProjectDropTests.cs). Drop a text style on the inspector and on the timeline. Both must link the file. Check and revert local overrides after switching styles. Dropping a texture identical to the inherited source on an instance creates an explicit override. Dropping the same file again on an existing explicit reference produces no change. Dropping the project font again preserves the selected face. Moved and renamed files remain associated by object ID.
3. [Video textures](../../Tests/NanoVideo.Export.Tests/CompositionTextureVersionTests.cs). Generate red and blue videos for the inherited value and instance override respectively. Check the preview at frames 3 and 24, then decode the exported video and verify the colors. The [precomposition font test](../../Tests/NanoVideo.Export.Tests/CompositionInstanceTests.cs) also checks pixel differences for project fonts, instance overrides, resets and text content.
4. [Components and worker](../../Tests/NanoVideo.Scripting.Tests/ComponentLifetimeTests.cs). Evaluate the same script across instances and precomposition paths. Verify frame number, compilation revision, instance identity and process ID separately. Request frames 9, 2 and 9 in order. After switching revisions, check disposal of old resources and preparation of new ones. Force-quit the worker and verify that a new run does not reuse resources from the terminated process.
5. [Errors and revocation](../../Tests/NanoVideo.Desktop.Ui.Tests/ComponentDebugTests.cs). Run a valid script for one frame, then write a source file containing an undefined symbol. The authorized preview identifies the last successful build and diagnostics refer to the new draft. After choosing Stop and Revoke Permission, the old frame inputs, outputs and PID disappear. Reopening retains the broken draft. Fixing it does not automatically restore permission. A [shader test](../../Tests/NanoVideo.Desktop.Ui.Tests/ScriptProjectTests.cs) compiles HLSL with relative includes, checks that the error points to line 2 of the corresponding `.hlsli` file and affects only materials with that pass enabled, then recompiles successfully after correction.
6. [Integrated project](../../Tests/NanoVideo.Export.Tests/DrawVersionTests.cs). A C# editor tool generates titles from chapters. After saving and reopening, the live component outputs a scale vector of `(1.5, 1.5)`. The drawing script uses a textured HLSL material. In both the preview and decoded MP4 from a standalone worker, the center pixel has red greater than green and green greater than blue. The pipeline refuses to run project code without permission.

## Rerun commands

Prepare the dependencies listed in the [README](../../README.md) and run the following commands from the repository root. Filters match test class names.

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
desktopFilter=$(printf 'FullyQualifiedName~%s|' \
        ProjectDropTests CompositionFieldTests MaterialInspectorTests StylePanelTests \
        UnifiedInspectorTests BlackboardTests MusicEditorTests MaterialGraphTests \
        SubgraphEditorTests ComponentInspectorTests AssetListInteractionTests ScopedHistoryTests \
        MaterialTableTests CompositionResourceWindowTests SourceMonitorTests AssetTreeTests \
        ScriptProjectTests ComponentDebugTests ConsoleTests IdeSyncTests InspectorFileTests)
exportFilter=$(printf 'FullyQualifiedName~%s|' \
        ComponentPipelineTests VectorScriptPipelineTests MaterialConsistencyTests \
        EditorToolPlanTests CompositionTextureVersionTests DrawVersionTests \
        CompositionInstanceTests WorkerProtocolTests)
dotnet test "$ui" -c Debug --no-restore -m:1 --filter "${desktopFilter%|}"
dotnet test Tests/NanoVideo.Scripting.Tests -c Debug --no-restore -m:1 --filter 'FullyQualifiedName~NanoVideo.Scripting.Tests'
dotnet test Tests/NanoVideo.Export.Tests -c Debug --no-restore -m:1 --filter "${exportFilter%|}"
```

## Native windows

The [native window probe](../../Tests/NanoVideo.Desktop.Ui.Tests/NativeVariantProbe.cs) opens a 1600 × 1020 workbench. Set the inspector width to 264 logical pixels and select a style file, a shape clip and a text clip in turn. Verify that the file name appears once, render order starts collapsed, expanding reveals its parameters and the linked style dropdown keeps the selection. The component panel is 320 logical pixels wide. Both live output and Current Frame Debug show 24 px at frame 0. Verify the PID and an accessible `Project.pdb` path as well.

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:1 -p:NanoVideoVariantProbe=true
images=$(mktemp -d)
dotnet "$ui/bin/VariantProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll" "$images" --inspectors
printf '%s\n' "$images"
```

The [file switching and texture tests](../../Tests/NanoVideo.Desktop.Ui.Tests/InspectorFileTests.cs) cycle through images, video, silent audio, MIDI without notes, fonts, styles, materials, timelines, graphs, C#, HLSL, includes, directories, unknown types and missing files at widths of 264 and 380 logical pixels. They then check mixed selections and clip selection. Each step checks the title and verifies media preview object IDs. Script permission stays off throughout. Native screenshots use one output pixel per logical pixel.

At both widths, deliver audio and image files to an effect instance's `Textures.pattern` using Avalonia events. The orange hint requests an image or video. The green hint permits the reference. Leaving or rejecting the drop leaves the project untouched. After dropping `Card.png`, verify an instance override and an unchanged shared material. Pin the inspector and switch the main panel to audio. The pinned window still shows the image. Inspect `inspector-drop.json` for the instance, field, source, override state and asset ID.

## Release workbench comparison

The [workbench probe](../../Tests/NanoVideo.Desktop.Ui.Tests/NativeWorkbenchProbe.cs) performs the same operations in a native window and headless environment. Each run uses a separate project, preferences and output directory.

| Scenario | Screenshots per environment | Checks |
| --- | ---: | --- |
| `inspector` | 6 | Pinned text panels, drivers and keyframes |
| `project` | 34 | Two-column project panel, switching between style assets and clip text, character formatting, anchors, console and menus |
| `components` | 4 | Beat and component bindings, previewing and running chapter tools |
| `source` | 12 | Independent source and program playheads, range selection, missing items and floating windows |

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:1 -p:NanoVideoNativeCheck=true
probe="$ui/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll"
images=$(mktemp -d)
for mode in native headless
do
    for scene in inspector project components source
    do
        dotnet "$probe" "$images/$mode-$scene" "--$mode-$scene" || exit 1
    done
done
printf '%s\n' "$images"
```

Workbench crops were saved at 2× scale. Across three languages, 12 pairs of character formatting and anchor crops had matching dimensions and selection states. Pixels differed between native and headless renders. The display was asleep during the first run and the native render timer returned `-6661`. All four native scenarios passed while the display was briefly kept awake.

**Outstanding checks.** The probe also sent AppKit mouse events to its own macOS window. The left button state was true on mouse down and false during all 17 moves. The system never started a drag session. Texture hints and drops in the native window used Avalonia drag events. Physical press, drag, release and cross-window dragging remain unverified. This run did not attach a Rider debugger or test Windows and Linux native windows.
