# Night Voyage

English · [简体中文](README.zh-CN.md)

![Opening frame with a sailboat crossing a moonlit harbour](Assets/封面.png)

Open the sample from the new project window. Choose the ordinary edition to start editing immediately. Choose the programming edition to inspect the same composition with a C# component, an editor tool and a shader material. Creating a project leaves script permissions unchanged.

Each edition creates a local project with four independent timeline files in `Assets/潮汐来信`. The three finished compositions run for 24 seconds at 30 fps. The artwork, graph, text style, test audio and optional scripts live together in that folder.

[story.json](Assets/story.json) holds the two titles, chapter names, layer labels and media filenames. These belong to the artwork and stay the same when the application language changes. If you rename an image, graph or shader, update its entry before rebuilding the sample.

| Timeline | Try this |
| --- | --- |
| `夜航.nvtimeline` | Scrub the 1920 × 1080 landscape. Select 远帆 and adjust its position or rotation keys to change the boat's passage. |
| `夜航 · 竖屏.nvtimeline` | Compare the 1080 × 1920 layout. The portrait variant has a separate background, a repositioned title and a local shooting star track. Rename a chapter in the landscape to see how a compatible change travels to the variant. |
| `雨停以前.nvtimeline` | Open the title instance and edit 主标题 or 英文副题. Both fields override the shared defaults just for this piece. |
| `共享片头.nvtimeline` | Edit the shared lettering or `主标题.nvstyle`. Compare the two 夜航 layouts with the local text in 雨停以前. |

## Try the ordinary edition

- Open either WAV file in the source monitor. Start with the named range 灯塔亮起 or 雨声渐远, then set new in and out points and place the selection on a spare track.
- On the 星屑 layer, adjust 星光强度 in the 星轨 filter. Zero removes the glints while leaving the sky and boat intact. The layer's opacity also responds to a shared audio controller. Its attack and release settings shape the response.
- The exposed 背景画面 image parameter accepts your own artwork when you use the composition as an instance. Track order determines the default layer order.

The two WAV files are filtered noise with different envelopes for checking waveforms, selections and audio response. All artwork is drawn from the [local illustration source](Illustration/Illustration.cs). The sample requires no personal tracks, scores, or reference images.

## Explore the programming edition

Review the project scripts before enabling execution. The project includes three editable source files.

| File | What to change |
| --- | --- |
| [Pulse.cs](Assets/Pulse.cs) | Adjust 起伏幅度 on the 星屑 component. The input reads normalized RMS from the test signal. Its 星光亮度 output multiplies the layer's opacity. |
| [星光.hlsl](Assets/星光.hlsl) | Change `warmth` in the generated `星光.nvmat` material to tint the glow around the drifting lights. |
| [Chapters.cs](Assets/Chapters.cs) | Open one of the three finished compositions and run 潮汐来信 → 生成章节标题. Review the proposed track, twelve clips and entrance keys. Confirm once to apply them or cancel to leave the composition unchanged. One undo removes the whole edit. |

## Rebuild and verify

After completing the [repository setup](../../README.md), run these commands from the repository root. The first redraws the five image layers and writes the editable node graph. The tests verify project creation and copying, ordinary and trusted rendering, editor tool output, catalog contents and short offline exports.

```sh
dotnet run --project templates/NightVoyage/Illustration -c Release -- templates/NightVoyage/Assets
dotnet test tests/NanoVideo.Application.Tests -c Release --filter 'FullyQualifiedName~NightVoyageProjectTests'
dotnet test tests/NanoVideo.Export.Tests -c Release --filter 'FullyQualifiedName~NightVoyageRenderTests'
```

Set `NANOVIDEO_VOYAGE_PROJECTS` to an empty destination to keep the two generated projects from the application tests. Set `NANOVIDEO_VOYAGE_PREVIEWS` to an output directory to keep the rendered previews from the export tests. The generated `封面.png` is a 960 × 540 render of the ordinary edition's first frame. Copy that file to `templates/NightVoyage/Assets` after reviewing it. The PNG files use Git LFS.
