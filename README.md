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

Animate titles, images and paths directly on the canvas. Each track can hold text, graphics, video with sound, audio, MIDI and nested compositions. Start with an empty timeline or replace shots in an [opener or transition template](#templates). Open the graph editor for custom effects or data-driven animation.

**Try an editable opening sequence.** Choose [夜航 · Night Voyage](templates/NightVoyage/README.md) in the new project window. Change one title and compare the landscape, portrait and second film. The [creator guide](docs/creator-workflow.md) follows the same design from source selection to export.

[![Night Voyage opening frame with a sailboat in moonlight](templates/NightVoyage/Assets/封面.png)](templates/NightVoyage/README.md)

## Features

- **[2D skeletal animation](docs/rig-animation.md).** Create a character in the Project panel. Double-click it to edit meshes, weights and two-bone IK in a dockable window. Reuse poses and motions across shots.
- **[Timed text](docs/materials-and-styles.md#give-words-their-own-timing).** Select a span of text and give it its own timing and animation. Particles emitted from the text outline follow its motion.
- **[Editor windows](docs/editor-windows.md).** Build tools and custom inspectors in project C# and AXAML. Project tools can also compile full Avalonia controls or load managed DLLs under project trust.
- **Motion design.** Edit text and Bézier paths, animate masks and strokes, then expose editable properties on each instance of a [nested composition](docs/motion.md). Standard paste makes an independent copy. Linked paste shares the design. Create a variant to inherit structural changes.
- **Editing and transitions.** Mark a range in the source monitor, save it and place it on a new layer, insert it or overwrite a shot. Trim, move and retime clips. Pick from 30 transitions. Expand clips and track groups to animate position, scale, opacity or effect parameters with keyframes.
- **Audio and MIDI.** [Mix multiple audio tracks](docs/tracks.md) and choose a separate source for each analyzer. Mark sections and chapters, or follow tempo and time signature changes in a MIDI file.
- **[Clip components](docs/components.md).** Start with an empty clip or replace its content. Combine per-character motion, layer motion, materials and particles. Drag a built-in VFX graph onto a title or an empty track, then edit the instance in the Inspector.
- **Visual programming.** Generate layers, apply filters to clips and groups, or build [custom transitions](docs/visual-programming.md) with two picture inputs. Write [C#](docs/scripting.md) for calculations and [2D drawing](docs/drawing.md), or use [HLSL](docs/hlsl.md) for image filters, transitions and compute passes.
- **Multiple timelines.** Keep a landscape video and a vertical cut in one project. Share media and graphs while keeping separate tracks, canvas sizes, frame rates and ranges.
- **[Materials and text styles](docs/materials-and-styles.md).** Share a look across timelines, override individual clips, and control stacking with track order or an explicit render queue.
- **[Inspector previews](docs/inspector-previews.md).** Select assets to audition them, drop a rig to preview a motion, or add custom drawing and interaction with scripts and native extensions.
- **[Component Inspector](docs/inspector-api.md).** Open **Add Component** to search by category, or drag a project script onto an editable layer. Expand each card independently. Click the picker beside an image, movie or material reference to search the project, preview a candidate and confirm the selection.
- **Workspace.** In Studio, the Project panel and Inspector flank the composition, source, graph and code views. Pin an extra inspector to compare two objects. The timeline takes the lower 38% of the default layout. Arrange the [dockable panels](docs/workbench.md) and save your layout separately from the project.
- **Video export.** Choose the frame size, rate and encoding [for each export](docs/export.md). Write MP4, MKV, WebM or MOV with optional alpha in ProRes 4444 and 4444 XQ.
- **Reusable effects.** Start with a blank effect or extract one from a layer. Link instances to the same definition, override individual values, then move the effect and its dependencies between projects with an [asset package](docs/asset-packages.md).
- **Local automation.** Use an [authorized MCP client](docs/mcp.md) to inspect the live project, preview a batch of edits, undo one change or queue a full-resolution frame or video.

## Quickstart

1. Select **New project → Blank project**. Set the project name, folder, canvas size and frame rate.
2. Drag two images from your file manager into the **Project** panel. Place them end to end on the same track. You can also drag files straight onto the timeline to import and place them in one step.
3. Drag **Cross dissolve** from **Built-in presets** onto the cut. Select the transition and set its duration to 2 seconds in the Inspector. Two 5-second images now overlap for 2 seconds, giving you 8 seconds of visuals. Press **Space** to preview.
4. To keep an overlay visible across the cut, choose **Create → Node graph → New generator** in Project. Drag the graph to the start of a track above the images and extend the effect clip to eight seconds.
5. Save with **Cmd/Ctrl + S**, then choose **File → Export video** to preview and configure the output.

You can preview and export the whole sequence without sound. To add sound, drag audio onto a timeline track. Importing it into Project alone leaves playback unchanged. Preview and export mix audible clips. Select a sampling source separately for audio-driven effects.

### Preview and inspect a shot

Drag the time ruler to scrub. Click empty space between clips to clear the selection or drag a rectangle to select clips. Neither action changes the playhead. Playback starts at full resolution on a new installation. Choose Full, 1/2, 1/4 or Auto in the Preview title bar. The preview menu remembers the last choice across projects and restarts. Full, 1/2 and 1/4 apply to the whole timeline image, including text, lines and particles. Pausing, releasing the ruler and stepping keep the selected scale and restore precise source frames and effect detail. Only Auto adapts to load and returns to full resolution when stopped. Export uses the output dimensions you select.

Click **fps** in the same title bar to follow the timeline or cap playback at 15, 24, 25, 30, 50 or 60 fps. A 60 fps timeline capped at 30 fps shows every other frame at the selected resolution. Audio plays at normal speed. You can still pause on any source frame and export at the original frame rate. The cap is remembered across projects and restarts independently of resolution.

Use the speaker and volume slider below Preview to adjust monitoring. Export levels stay unchanged. To add text or a shape at the playhead, use Toolbar below Project in the Studio layout or open **View → Toolbar**.

Single-click a project file to inspect it. Pin the inspector to compare two items. Drag an image or video to a compatible texture slot. Choose **Text** under **Built-in** in the primary content source picker. Dragging a text style to Inspector or a timeline text clip links the file. Import fonts into Project and assign them through the Project font field.

To work with a local client, open **Preferences → MCP** in the welcome window or the editor and register that client. Registration grants access to open projects on this profile. See [permissions and setup](docs/mcp.md) and [tool examples and recovery](docs/mcp-tools.md).

## Templates

Expand **Video effects** in **New project** and choose a [cinematic opener, snowfall opener, ribbon transition or vertical speed cut](templates/README.md). Import your footage, select **Shot A** or another sample shot and change its source under **Content**. Animation curves and transitions stay in place.

| Cinematic opener | Snowfall opener | Ribbon transition | Vertical speed cuts |
| :---: | :---: | :---: | :---: |
| ![Cinematic opener](docs/assets/cinematic-opener.png) | ![Snowfall opener](docs/assets/snowfall-opener.png) | ![Ribbon transition](docs/assets/ribbon-transition.png) | ![Vertical speed cuts](docs/assets/vertical-cuts.png) |

The Night Voyage sample includes original artwork and test audio. Enable the programming option to add a C# component, an editor tool and an HLSL material. Expand **Music visualization** to see eight more templates. The section starts collapsed.

<details>
<summary>Show music visualization examples</summary>

| Neon Sunset · 霓虹落日 | Orbital Eclipse · 星轨日蚀 | Ink Mountains · 水墨远山 |
| :---: | :---: | :---: |
| ![Pink spectrum bars reflected below a sunset](docs/assets/neon-sunset.png) | ![Waveforms orbiting an eclipse](docs/assets/orbital-eclipse.png) | ![A spectrum over a lake beneath misty mountains](docs/assets/ink-mountains.png) |

</details>

For examples of music-driven layers, see [note grouping](docs/note-groups.md) and [music effects](docs/music-effects.md). Drag a [node group](node-groups/README.md) into an editable graph and connect its layer to the graph output or a compositor. [Save a personal template or install one in a custom category](docs/library.md) to reuse a complete arrangement. Applying a template to an open project creates an independent copy of the template’s active timeline, including its clips, markers, range and sampling bindings.

## Make a vertical cut

In the **Project** panel, right-click the landscape version and choose **Duplicate timeline**. Choose **Create variant** to keep receiving changes from the landscape source. Open **Visuals → Timeline settings and range** and set the canvas to 1080 × 1920 and the in and out points to 20 and 30 seconds. Double-click a timeline file in Project to switch versions.

| Animation mode | First frame | Use it for |
| --- | --- | --- |
| Excerpt | Animation starts at 20 s | Keep motion driven by the original animation clock. |
| Standalone edit | Animation starts at 0 s | Restart a title fade driven by the animation clock. |

Both modes sample seconds 20 through 30 of the original timeline. Clips, transitions and chapters stay aligned. Editing a [shared effect graph or subgraph](docs/timelines.md) updates all its uses. Change instance properties to adjust one clip.

## Project files

A project has one resource root, `Assets/`. Organize folders by scene, sequence or team. A title, its shader and its video can share a folder. The Project panel can show a single tree or a folder tree next to a list with resizable thumbnails. Search by name or enter `t:Material`, `t:Shader`, `t:TextStyle` or `t:Timeline`.

| File | Contents |
| --- | --- |
| `.nvproj` | Format v1 manifest, asset references, named subclips and active timeline ID |
| `.nvtimeline` | Tracks, groups, clips, effects, transitions, keyframes, markers, canvas, frame rate and range |
| `.nvgraph` | A generator, filter or transition. Graphs with compatible nodes and ports can be nested directly. |
| `.nvasset` | A typed DataAsset such as an editable event score or a shared configuration |
| `.cs` | C# nodes, real-time components, editor tools and shared classes |
| `.asmdef` and `.asmref` | Script assembly definitions and folder assignments |
| `.hlsl` and `.hlsli` | Shader entry points and shared includes |
| `.nvmat` | A material with shader references, passes, values and textures |
| `.nvstyle` | Optional shared text style with local clip and character overrides |
| `.ttf`, `.otf`, `.ttc`, `.otc` | Font or font collection referenced by ID and face index |
| `.nvpackage` | Selected files, folders, dependencies and variant relationships for transfer across projects |
| `.meta` | Stable file or folder ID, type and applicable import settings |
| `.sln` and `.csproj` | IDE files generated beside the manifest |

Use the Project panel to move files or create independent copies. If you move files outside NanoVideo, move their adjacent `.meta` files too. Keep those files under version control. This release reads and writes v1 only. Keep a separate copy of projects from incompatible releases.

NanoVideo imports external media, including audio, into `Assets/`. Files already in that folder are registered in place. Move the entire project folder when transferring a project. Snapshots in `backup/` preserve project state. Keep the source media and fonts with the project. Keep `Caches/` out of version control. It holds imported objects, media analysis, IDE files and compiled assemblies. After closing the project you can remove it and reopen to rebuild. Custom importers require a working script build and permission to run. Keep `versions/` with the project. It contains variant baselines and retained output dependencies. Manage these under **File → Output versions**.

Opening or refreshing a project updates the import cache for all assets, including folders, timelines, graphs, scripts, fonts and data files. Right-click an asset or folder and choose **Reimport** to rebuild the selection. Reimporting a generated child runs its parent importer. **Assets → Reimport all** also regenerates IDE references and recompiles project scripts.

Choose **Create → C# script** in any folder. Open an editable effect graph or subgraph, then right-click the script and choose **Add to graph**. Double-click a script to open the configured IDE. To edit a single file inside NanoVideo, use **Open with → Built-in editor**. The [IDE guide](docs/script-projects.md) covers preferences, regeneration and recovery.

See [settings pages and project defaults](docs/settings.md) for local preferences, shared defaults and custom C# pages. Authorized editor tools can run in the desktop process.

**Script permissions.** Open unfamiliar projects in safe mode and review the source first. The script worker can access your files and network. Full Avalonia tools run in the desktop process. Trust saved on this device also covers later edits made outside the app. Revoke it under **Code → Stop and revoke trust**.

**Compatibility.** The project format remains v1. Keep a copy before using new features. Earlier builds cannot run reusable layer definitions and may drop their fields when saving. Use the original copy if you roll back.

Select images, audio, video or MIDI in the Project panel to adjust [import settings](docs/media.md#media-import-settings). Expand a MIDI file to find its read-only event score. Adjust the parent and reimport, or extract an independent `.nvasset` to edit notes. Ordinary JSON stays a text asset. See [data assets, custom importers and menus](docs/asset-scripts.md) and the [pipeline developer guide](docs/development.md#asset-import-and-script-builds).

## Command line

With `nano-video` on your `PATH`, open a project, export its active timeline or a specific timeline, or measure preview performance.

```sh
nano-video "Aurora/Aurora.nvproj"
nano-video --export "Aurora/Aurora.nvproj" "full.mp4"
nano-video --export "Aurora/Assets/Portrait.nvtimeline" "portrait.mp4"
nano-video --export "Aurora/Assets/Portrait.nvtimeline" "approved.mp4" --version "$VERSION_ID"
nano-video --script-project "Aurora/Aurora.nvproj"
nano-video --measure-preview "Aurora/Aurora.nvproj"
nano-video --measure-preview "Aurora/Aurora.nvproj" --simplified
```

The CLI refuses to overwrite an existing file. An unresolved variant conflict in the selected timeline or one of its nested compositions stops the export. To render an earlier version, set `VERSION_ID` to the full retained version ID for that output timeline. The command verifies the saved dependencies and stops if required content is missing or has changed.

Append `--trust-code` to an export only after reviewing and trusting the project's scripts, including the selected version. Saved versions carry no script permissions. The preview benchmark closes its window when it finishes. The optional `--simplified` flag measures reduced particle drawing during playback and scrubbing. The first frame, paused view and exports use full detail.

## Run from source

The engine supplies data types, lifecycle APIs and compiler and rendering infrastructure. Precompiled built-in modules ship with it and register automatically without project script permission. See the [developer guide](docs/development.md).

NanoVideo uses Avalonia and SkiaSharp. Build on Apple silicon with macOS 14+, Homebrew and Xcode Command Line Tools, or on Windows x64 with Scoop and WinGet. Start with Git and native PowerShell 7.2+. The setup script prepares Git LFS, the .NET SDK selected by [global.json](global.json), the build tools and a pinned FFmpeg SDK. The first setup and NuGet restore require network access or populated caches.

Choose Auto, CPU or GPU independently for preview decoding, export decoding and H.264 or HEVC encoding. Auto can fall back to software at startup. GPU reports an error if the required hardware path is unavailable. [Media playback](docs/media.md) uses CoreAudio or WASAPI. Packages include `ffmpeg` for audio preparation and `ffprobe` for inspection.

### Build and launch

Run from the repository root. Git LFS stores the icon, sample layers and README images.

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

See the [developer guide](docs/development.md), [architecture](docs/architecture.md), [packaging guide](docs/publishing.md) and [platform validation notes](docs/validation/README.md).

Keep personal projects in `LocalProjects/`, reference media in `References/` and build outputs in `artifacts/`. Keep music, scores, artwork and machine-specific paths out of version control.
