<p align="center">
  <img src="src/VisualMusic.Desktop/Assets/AppIcon.png" width="112" alt="Visual Music conductor icon" />
</p>

<h1 align="center">Visual Music</h1>

<p align="center">A timeline editor for music visuals on macOS and Windows</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="#quickstart">Quickstart</a> ·
  <a href="#templates">Templates</a> ·
  <a href="#command-line">Command line</a> ·
  <a href="#run-from-source">Run from source</a>
</p>

Drag artwork and video onto the timeline, arrange your shots and drop transitions on cuts. To keep a spectrum or falling notes moving across shots, place a generator on a separate visual track and bind it to audio or MIDI. Open the graph editor when you want to customize the effect.

![An earlier version of the Visual Music workspace](docs/assets/screenshot.png)

## Features

- **Editing and transitions.** Trim, move and retime clips. Pick from 30 transitions. Expand clips and track groups to animate position, scale, opacity or effect parameters with keyframes.
- **Audio and MIDI.** [Mix multiple audio tracks](docs/tracks.md) and choose a separate source for each analyzer. Mark sections and chapters, or follow tempo and time signature changes in a MIDI file.
- **Visual programming.** Generate layers, apply filters to clips and groups, or build [custom transitions](docs/visual-programming.md) with two picture inputs. Write [C#](docs/scripting.md) for calculations and [2D drawing](docs/drawing.md), or use [SkSL](docs/rendering.md) for shader effects.
- **Multiple timelines.** Keep a landscape video and a vertical cut in one project. Share media and graphs while keeping separate tracks, canvas sizes, frame rates, ranges and export settings.
- **Workspace.** In Studio, Assets and Properties flank a tabbed area for preview, graphs and code. The timeline takes the lower 38% of the default layout. Arrange the [dockable panels](docs/workbench.md) and save your layout separately from the project.
- **Video export.** Render a timeline or a selection to [MP4](docs/export.md) with H.264 or HEVC and chapter markers.

## Quickstart

1. Choose **New project** and start with a blank project. Pick a song now or drag audio onto the timeline later.
2. Drag two images from your file manager into **Assets**. Place them end to end on the same visual track. You can also drag files straight onto the timeline to import and place them in one step.
3. Drag **Cross dissolve** from **Built-in presets** onto the cut. Select the transition and set its duration to 2 seconds in Properties. Two 5-second images now overlap for 2 seconds, giving you 8 seconds of visuals. Press **Space** to preview.
4. To add an overlay that continues across the cut, create a generator under **Effect graphs**, drag it to the start of a separate visual track above the images and extend the effect clip to the end of the song.
5. Save with **Cmd/Ctrl + S**, then choose **File → Export video** to render an MP4.

Importing audio into Assets alone leaves it out of playback. Preview and export mix the audible tracks on the timeline. The transition changes only the visual track, so a longer song will keep playing. Extend the last image or set an export range to match the visuals.

## Templates

New projects use format v2. The welcome screen and library show compatible templates only. These images illustrate the visual styles of earlier templates retained in the repository.

| Neon Sunset · 霓虹落日 | Orbital Eclipse · 星轨日蚀 | Ink Mountains · 水墨远山 |
| :---: | :---: | :---: |
| ![Pink spectrum bars reflected below a sunset](docs/assets/neon-sunset.png) | ![Waveforms orbiting an eclipse](docs/assets/orbital-eclipse.png) | ![A spectrum over a lake beneath misty mountains](docs/assets/ink-mountains.png) |

For examples of music-driven layers, see [circular spectra and scrolling notes](docs/march-effects.md) or [curved light trails](docs/suite-effects.md). Drag a [node group](NodeGroups/README.md) into an editable graph and connect its layer to the graph output or a compositor. [Save a personal template](docs/library.md) to reuse a complete arrangement. Applying a template to an open project creates a new timeline with your existing audio, MIDI, markers and range. Assign sampling sources to the imported effects in Properties.

## Make a vertical cut

In **Assets → Timeline**, right-click the landscape version and choose **Duplicate timeline**. Open **Visuals → Timeline settings and range** and set the canvas to 1080 × 1920 and the in and out points to 20 and 30 seconds. Double-click a timeline file in Assets to switch versions.

| Animation mode | First frame | Use it for |
| --- | --- | --- |
| Excerpt | Animation starts at 20 s | Keep motion driven by the original animation clock. |
| Standalone edit | Animation starts at 0 s | Restart a title fade driven by the animation clock. |

Both modes sample seconds 20 through 30 of the original timeline. Clips, transitions and chapters stay aligned. Editing a [shared effect graph or subgraph](docs/timelines.md) updates all its uses. Change instance properties to adjust one clip.

## Project files

| File | Contents |
| --- | --- |
| `.vmusic` | v2 project manifest, media and file references, active timeline ID |
| `Assets/Timelines/*.vmtimeline` | Tracks, groups, clips, effect instances, transitions, keyframes, markers, canvas, range and export settings |
| `Assets/Media/` | Images, video, audio, MIDI and event scores copied into the project |
| `Assets/Effects/*.vmgraph` | Generator, filter and transition graphs |
| `Assets/Graphs/*.vmgraph` | Reusable subgraphs |
| `Assets/Scripts/` | Shared C# and SkSL source files |

This version opens v2 projects only. Earlier projects remain untouched.

Audio files are linked by default. Before moving a project, choose **Assets → Collect project assets** and copy the entire project folder. Backups live in `backup/`. You can rebuild `caches/` after closing the project.

To create a script, open an editable effect graph or subgraph, select the scripts folder in **Assets**, choose **New script**, then right-click the script and choose **Add to graph**. To [edit in Rider](docs/script-projects.md), select it as your external editor and choose **Code → Open script project in IDE**.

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
