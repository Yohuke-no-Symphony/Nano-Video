<p align="center">
  <img src="src/VisualMusic.Desktop/Assets/AppIcon.png" width="112" alt="Visual Music conductor icon" />
</p>

<h1 align="center">Visual Music</h1>

<p align="center">A node-based music visualizer for macOS and Windows</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="#quickstart">Quickstart</a> ·
  <a href="#templates">Templates</a> ·
  <a href="#command-line">Command line</a> ·
  <a href="#run-from-source">Run from source</a>
</p>

Visual Music turns audio, MIDI and artwork into video. Start with one track and a template. In the node graph, you can make the spectrum curve as the music gets louder, light up a trail for each note or move the camera between scenes.

![Visual Music showing the Aurora Peaks template, its node graph and the audio timeline](docs/assets/screenshot.png)

## Features

- **Audio and MIDI.** Analyze individual stems, align them on the timeline and follow tempo and time signature changes in a [MIDI file](docs/tracks.md).
- **Visual programming.** Connect waveforms, spectra and notes to layers. Use [branches and loops](docs/visual-programming.md) to switch scenes or repeat a shape without writing code.
- **Multiple timelines.** Keep a landscape video and a vertical cut in one project. Share effects through subgraphs and set the framing, frame rate and range for each version.
- **Workspace.** Arrange the [dockable panels](docs/workbench.md) for editing, coding or previewing. Save your layout separately from the project.
- **Custom nodes.** Write [C#](docs/scripting.md) for calculations and [2D drawing](docs/drawing.md), or use [SkSL](docs/rendering.md) for shader effects.
- **Video export.** Render the whole track or a selection to [MP4](docs/export.md) with H.264 or HEVC and chapter markers.

## Quickstart

1. Choose **New project** (新建工程) and select **极光雪岭** (Aurora Peaks), the template shown above.
2. Pick an audio file for **主音轨** (master audio), name the project and click **创建工程**. Press **Space** to preview.
3. In the node graph, find **响度 → 弧高**. Change **输出终点** from `95` to `60` and press **Enter**. The spectrum now bends less during loud passages.
4. Save with **Cmd/Ctrl + S**, then choose **File → Export video** to render an MP4.

The master track supplies the audio in the finished video. You can use a separate drum stem to drive particles and still hear the original mix. To change the mix, right-click an audio file in **Assets** and choose **Set as master audio**.

## Templates

Six of the [eight built-in templates](Templates/README.md) need only an audio file. Each starts at 1920 × 1080 and 60 fps. Try these edits in your own copy.

| Neon Sunset · 霓虹落日 | Orbital Eclipse · 星轨日蚀 | Ink Mountains · 水墨远山 |
| :---: | :---: | :---: |
| ![Pink spectrum bars reflected below a sunset](docs/assets/neon-sunset.png) | ![Waveforms orbiting an eclipse](docs/assets/orbital-eclipse.png) | ![A spectrum over a lake beneath misty mountains](docs/assets/ink-mountains.png) |
| Change the reflection’s vertical scale from `-0.134` to `-0.2` to lengthen it. | Try 12 copies spaced 30° apart instead of 24 at 15°. | Lower the minimum opacity below `0.33` to fade the spectrum during quiet passages. |

With a score and artwork, try [circular spectra and scrolling notes](docs/march-effects.md) or [curved light trails](docs/suite-effects.md). To add just one effect, drag a [node group](NodeGroups/README.md) into an existing graph and connect its layer to the compositor or video output. You can also [save your own templates and groups](docs/library.md).

## Make a vertical cut

In the timeline panel, click **Duplicate current timeline**, then **Timeline settings and range**. Set the canvas to 1080 × 1920 and the in and out points to 20 and 30 seconds. Both modes play the same ten seconds of audio.

| Animation mode | First frame | Use it for |
| --- | --- | --- |
| Excerpt | Animation starts at 20 s | Keep the original camera and particle motion. |
| Standalone edit | Animation starts at 0 s | Start a new title fade or transition. |

A [shared subgraph](docs/timelines.md) updates every timeline that uses it. Expose position and scale as inputs to adjust each composition independently.

## Project files

| File | Contents |
| --- | --- |
| `.vmusic` | Project manifest, asset references and active timeline |
| `Assets/Timelines/*.vmtimeline` | One video's tracks, main graph, scenes, canvas, range and export settings |
| `Assets/Graphs/*.vmgraph` | A reusable subgraph |
| `Assets/Scripts/` | Shared C# and SkSL source files |

Audio files are linked by default. Before moving a project, choose **Assets → Collect project assets** and copy the entire project folder. Backups live in `backup/`. You can rebuild `caches/` after closing the project.

To create a script, select the scripts folder in **Assets**, choose **New script**, then right-click the script and choose **Add to graph**. To [edit in Rider](docs/script-projects.md), select it as your external editor and choose **Code → Open script project in IDE**.

**Script permissions.** Open unfamiliar projects in safe mode and review the source first. The script worker can access your files and network. Trust saved on this device also covers later edits made outside the app. Revoke it under **Code → Stop and revoke trust**.

## Command line

With `VisualMusic.Desktop` on your `PATH`, open a project, export its active timeline or a specific timeline, or measure preview performance.

```sh
VisualMusic.Desktop "Aurora/Aurora.vmusic"
VisualMusic.Desktop --export "Aurora/Aurora.vmusic" "full.mp4"
VisualMusic.Desktop --export "Aurora/Assets/Timelines/Portrait.vmtimeline" "portrait.mp4"
VisualMusic.Desktop --measure-preview "Aurora/Aurora.vmusic"
```

The CLI refuses to overwrite an existing file. Append `--trust-code` to an export only after reviewing and trusting the project's scripts. The preview benchmark closes its window when it finishes.

## Run from source

Visual Music uses Avalonia and SkiaSharp and targets Apple silicon Macs and Windows x64. Install Git LFS and the .NET 10.0.4xx SDK specified in [global.json](global.json). Put `ffmpeg`, `ffprobe` and `ffplay` on your `PATH` or [configure their locations](docs/media.md). The first restore needs NuGet access or a populated package cache.

### Build and launch

Run from the repository root. Git LFS stores the icon and README images.

```sh
git lfs install --local
git lfs pull
dotnet restore VisualMusic.sln
dotnet build VisualMusic.sln -c Release --no-restore
dotnet run --project src/VisualMusic.Desktop -c Release --no-build
```

### Test and package

```sh
dotnet test VisualMusic.sln -c Release --no-build
```

You can also open [VisualMusic.sln](VisualMusic.sln) in Rider and run `VisualMusic.Desktop`, or build and test with PowerShell 7 using `pwsh -NoProfile -File ./scripts/build.ps1`.

See the [architecture](docs/architecture.md), [packaging guide](docs/publishing.md) and [platform validation notes](docs/validation/README.md). The detailed guides are in Simplified Chinese.

Keep personal projects in `LocalProjects/`, reference media in `References/` and build outputs in `artifacts/`. Keep music, scores, artwork and machine-specific paths out of version control.
