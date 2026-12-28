<p align="center">
  <img src="src/NanoVideo.Desktop/Assets/AppIcon.png" width="112" alt="NanoVideo conductor icon" />
</p>

<h1 align="center">NanoVideo</h1>

<p align="center">2D motion design and video compositing for macOS and Windows</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="#quickstart">Quickstart</a> ·
  <a href="#templates">Templates</a> ·
  <a href="#command-line">Command line</a> ·
  <a href="#run-from-source">Run from source</a>
</p>

Animate titles, images and paths directly on the canvas. Each track can hold text, graphics, video with sound, audio, MIDI and nested compositions. Start with an empty timeline and open the graph editor for custom effects or data-driven animation.

![An earlier version of the NanoVideo workspace](docs/assets/screenshot.png)

## Features

- **Motion design.** Edit text and Bézier paths, animate masks and strokes, then expose selected text and images for each instance of a [nested composition](docs/motion.md). Standard paste makes an independent copy. Linked paste shares the design.

- **Editing and transitions.** Trim, move and retime clips. Pick from 30 transitions. Expand clips and track groups to animate position, scale, opacity or effect parameters with keyframes.
- **Audio and MIDI.** [Mix multiple audio tracks](docs/tracks.md) and choose a separate source for each analyzer. Mark sections and chapters, or follow tempo and time signature changes in a MIDI file.
- **Visual programming.** Generate layers, apply filters to clips and groups, or build [custom transitions](docs/visual-programming.md) with two picture inputs. Write [C#](docs/scripting.md) for calculations and [2D drawing](docs/drawing.md), or use [SkSL](docs/rendering.md) for shader effects.
- **Multiple timelines.** Keep a landscape video and a vertical cut in one project. Share media and graphs while keeping separate tracks, canvas sizes, frame rates, ranges and export settings.
- **Workspace.** In Studio, Assets and Properties flank a tabbed area for preview, graphs and code. The timeline takes the lower 38% of the default layout. Arrange the [dockable panels](docs/workbench.md) and save your layout separately from the project.
- **Video export.** Render a timeline or a selection to [MP4](docs/export.md) with H.264 or HEVC and chapter markers.

## Quickstart

1. Choose **New project** and start with a blank project. Pick a song now or drag audio onto the timeline later.
2. Drag two images from your file manager into **Assets**. Place them end to end on the same track. You can also drag files straight onto the timeline to import and place them in one step.
3. Drag **Cross dissolve** from **Built-in presets** onto the cut. Select the transition and set its duration to 2 seconds in Properties. Two 5-second images now overlap for 2 seconds, giving you 8 seconds of visuals. Press **Space** to preview.
4. To add an overlay that continues across the cut, create a generator under **Effect graphs**, drag it to the start of a separate track above the images and extend the effect clip to the end of the song.
5. Save with **Cmd/Ctrl + S**, then choose **File → Export video** to render an MP4.

Importing audio into Assets alone leaves it out of playback. Preview and export mix the audible tracks on the timeline. The transition changes only the visual track, so a longer song will keep playing. Extend the last image or set an export range to match the visuals.

## Templates

All eight bundled projects use format v2. Choose a template in the welcome screen or add it to an existing project from the library.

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
| `.nvproj` | v3 project manifest, media and file references, active timeline ID |
| `Assets/Timelines/*.nvtimeline` | Tracks, groups, clips, effect instances, transitions, keyframes, markers, canvas, range and export settings |
| `Assets/Media/` | Images, video, audio, MIDI and event scores copied into the project |
| `Assets/Effects/*.nvgraph` | Generator, filter and transition graphs |
| `Assets/Graphs/*.nvgraph` | Reusable subgraphs |
| `Assets/Scripts/` | Shared C# and SkSL source files |

This version reads v2 and v3 projects and writes v3. Opening a v2 project converts it in memory. Before overwriting it, NanoVideo backs up the original project files under `backup/v2-*/`. Media files remain linked. Clients that only support v2 cannot open v3.

Audio files are linked by default. Before moving a project, choose **Assets → Collect project assets** and copy the entire project folder. Backups live in `backup/`. You can rebuild `caches/` after closing the project.

To create a script, open an editable effect graph or subgraph, select the scripts folder in **Assets**, choose **New script**, then right-click the script and choose **Add to graph**. To [edit in Rider](docs/script-projects.md), select it as your external editor and choose **Code → Open script project in IDE**.

**Script permissions.** Open unfamiliar projects in safe mode and review the source first. The script worker can access your files and network. Trust saved on this device also covers later edits made outside the app. Revoke it under **Code → Stop and revoke trust**.

## Command line

With `NanoVideo.Desktop` on your `PATH`, open a project, export its active timeline or a specific timeline, or measure preview performance.

```sh
NanoVideo.Desktop "Aurora/Aurora.nvproj"
NanoVideo.Desktop --export "Aurora/Aurora.nvproj" "full.mp4"
NanoVideo.Desktop --export "Aurora/Assets/Timelines/Portrait.nvtimeline" "portrait.mp4"
NanoVideo.Desktop --measure-preview "Aurora/Aurora.nvproj"
```

The CLI refuses to overwrite an existing file. Append `--trust-code` to an export only after reviewing and trusting the project's scripts. The preview benchmark closes its window when it finishes.

## Run from source

NanoVideo uses Avalonia and SkiaSharp. Build on Apple silicon with macOS 14+, Homebrew and Xcode Command Line Tools, or on Windows x64 with Scoop and WinGet. Start with Git and native PowerShell 7.2+. The setup script prepares Git LFS, the .NET SDK selected by [global.json](global.json), the build tools and a pinned FFmpeg SDK. The first setup and NuGet restore require network access or populated caches.

Choose Auto, CPU or GPU independently for preview decoding, export decoding and H.264 or HEVC encoding. Auto can fall back to software at startup. GPU reports an error if the required hardware path is unavailable. [Media playback](docs/media.md) uses CoreAudio or WASAPI. Packages include `ffmpeg` for audio preparation and `ffprobe` for inspection.

### Build and launch

Run from the repository root. Git LFS stores the icon and README images.

```sh
pwsh -NoProfile -File ./install-dependency.ps1
git lfs install --local
git lfs pull
pwsh -NoProfile -File ./build-native.ps1 -Configuration Release
dotnet restore NanoVideo.sln
dotnet build NanoVideo.sln -c Release --no-restore
dotnet run --project src/NanoVideo.Desktop -c Release --no-build
```

### Test and package

```sh
dotnet test NanoVideo.sln -c Release --no-build
```

For Rider, build the native libraries in the same configuration as [NanoVideo.sln](NanoVideo.sln). Run `pwsh -NoProfile -File ./scripts/build.ps1` to build both layers and run the tests. Use `pwsh -NoProfile -File ./scripts/publish.ps1` for a portable ZIP. At a release tag, `pwsh -NoProfile -File ./release.ps1` also produces a macOS DMG or Windows installer on the host platform.

NanoVideo is distributed under [GPLv3](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for the AegiNext contributions and runtime dependencies.

See the [architecture](docs/architecture.md), [packaging guide](docs/publishing.md) and [platform validation notes](docs/validation/README.md). The detailed guides are in Simplified Chinese.

Keep personal projects in `LocalProjects/`, reference media in `References/` and build outputs in `artifacts/`. Keep music, scores, artwork and machine-specific paths out of version control.
