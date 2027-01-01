# Make a second production with Night Voyage

English · [简体中文](creator-workflow.zh-CN.md)

Select [Night Voyage](../templates/NightVoyage/README.md) in File → New Project. Start with the standard edition to edit titles and sound, animate and export. Create the programmable edition to edit components or generate chapter titles. Both store their layers and test audio in the project.

[![Night Voyage opening](../templates/NightVoyage/Assets/封面.png)](../templates/NightVoyage/README.md)

See [creator workflow validation](validation/creator-workflow.md) for playback, disk use after copying and export from a release package.

## Change one thing on screen

Double-click `Assets/潮汐来信/夜航.nvtimeline` and scrub to watch the distant sail (远帆) move and rotate. Select the layer and change values in Inspector. Drag a numeric label for continuous preview and release for one undo step. Pin the object in a new Inspector before opening another composition so you can return to it. Float Styles or a pinned Inspector for side-by-side text and effect editing.

| Goal | Start here | Scope |
| --- | --- | --- |
| Change only the second production's title | Open 雨停以前, select the opening and edit the main title or English subtitle under Published Parameters | This opening instance |
| Change one character | Open 共享片头, select a text clip, highlight a character in the body and choose formatting or fill | Instances inheriting that source text and formatting |
| Repeat a type treatment | Use Save As in Styles, then Link on other text clips | Linked text tracks the shared style. Apply copies the current look once |
| Edit the portrait layer structure | Open 夜航 · 竖屏 and move the meteor layer or change the portrait background | Productions using that portrait variant |
| Change occlusion | Move a track upward within its group | Default stacking follows track order. Adding a material preserves it |

The four character buttons toggle bold, italic, underline and strikethrough. Mixed regular and bold text shows a dash at the upper right of B. The nine-point anchor positions all text in its box independently of character selection. See [Text, materials and render order](materials-and-styles.md).

## Audition a range and insert it

1. Double-click a WAV file in Project. Source Preview has its own playhead, leaving the program playhead in place. Use side-by-side views on wide screens or tabs on narrow screens. Press Space to listen. Keyboard shortcuts follow focus.
2. Open 灯塔亮起 or 雨声渐远, or press **I** and **O** on the source for in and exclusive out points. Zoom the waveform to individual samples and use the spectrum to locate sound changes. Filtered noise simulates tides and rain in the sample WAVs.
3. Use **+** to save a named, searchable range. Drag the original file for its full length, or the current preview or named subclip for just that range. Video can supply picture or original sound independently. Editing or removing a subclip preserves existing cuts.
4. Position the program playhead and choose placement. Undo reverses the whole operation. Locked tracks or transitions that cannot be split safely block insertion.

Suppose the original shot spans seconds 40–52, the program playhead is at 40 and the source range is 6–12.

| Placement | Seconds 40–46 | Original shot |
| --- | --- | --- |
| New layer | On a higher track | Unchanged |
| Insert | On the target track | Moves to 46–58. Only other tracks participating in synchronized insertion move with it |
| Overwrite | Replaces the target picture | Last six seconds still play at 46–52 |

## Drive the picture with a signal

In 夜航 select 星屑 and expand opacity's property drivers. Compare Manual with This Frame and disable one step. Set 星光强度 on 星轨 to zero and check that sky and boat remain visible. Restore the value to keep adjusting.

- Open Playback → Music Sources or enter through Add Driver. Waveform energy, frequency bands, beats and MIDI can drive several targets with individual ranges, response curves, attack and release.
- With only a mix, estimate beats automatically and audition the metronome alongside the original. Drag the first beat to shift the whole grid or later beats for local adjustments. You can set BPM and first beat manually. Correct estimates by ear.
- Drivers run in list order. Multiplying 80% manual scale by 1.2 then adding 10 percentage points yields 106%. Adding first yields 108%. Disable all to return to 80%. Leave original animation intact.
- Convert a range to keyframes to edit individual results. Only result keys apply inside, with live drivers outside. Restore Live removes result keys and preserves original animation and drivers.

## Extract a design from existing shots

Select clips, consecutive layers or a whole group and choose Extract as Asset. Review files to create and shared references to keep. Confirmation replaces the selection in place with a clip referencing the new composition. Adjust the selection if it includes only one side of a transition or extraction would alter occlusion.

| Goal | Action |
| --- | --- |
| Different text, images or strength per video | Publish properties in the source composition and change instance parameters. Edit Internal Properties can also adjust existing values |
| Animate one occurrence | Add offsets, local keyframes or drivers. Reset values, animation and drivers separately. Reordering inherited drivers makes order local |
| Add internal layers and keep receiving changes | Right-click the composition in Project and create a variant. Nonconflicting source changes merge automatically |
| Maintain independently | Make an independent copy and check which media and effects remain shared. Optionally duplicate nested compositions, effect graphs and component scripts |

If a source layer disappears or layout conflicts, open Review Variant Updates in Console. Compare the current and proposed versions at the same frame. Keep local, accept source or rebind each item. Resolve once for all productions sharing the variant. Cancelling preserves the design.

## Give creators adjustable controls

Create the programmable Night Voyage edition. Inspect scripts before granting trust. Double-click `.cs`, `.hlsl` or `.hlsli` to open the external IDE by default. Change this in Preferences → External Tools or right-click for the built-in editor. The workbench maintains matching `.sln` and `.csproj` files alongside the project. Use safe mode first for unfamiliar projects.

| File | Try it | Execution |
| --- | --- | --- |
| [Pulse.cs](../templates/NightVoyage/Assets/Pulse.cs) | Select 星屑, adjust 起伏幅度 and observe 星光亮度 driving opacity | During preview and export. Disable the component individually |
| [星光.hlsl](../templates/NightVoyage/Assets/星光.hlsl) and project material `星光.nvmat` | Adjust instance `warmth`, reset and double-click the shared material to compare | During rendering in material pass order |
| [Chapters.cs](../templates/NightVoyage/Assets/Chapters.cs) | In either production go to Code → Project Editor Tools and choose 潮汐来信/生成章节标题. Cancel once, then preview and apply all | Manual. One application adds 12 titles and entrance animations. One undo removes the batch |

Live components attach to clips, tracks or groups. Scripts also work as nodes and graphs can connect directly to materials. For compilation errors, inspect Console for diagnostics and the version in use, then navigate to the object or source. Trusted preview can use the last successful version while current source remains on disk. Fix errors before exporting. See [Scripts and IDEs](script-projects.md).

## Save and deliver

- Copy files anywhere under `Assets/`. Workbench import copies external files into the project. Move registered files with their matching `.meta` in the system file manager. Right-click in Project to check references.
- Composition edits and project files have separate undo histories. After changing a title, importing media and placing it on the timeline, undo twice in Timeline to remove the clip and restore the title. Imported media stays.
- Use File → Output Versions to retain the current version when needed. Deliver `Assets/` and `versions/` with the project. The `.nvproj` alone cannot restore the work.
- Use File → Export Video for the current production. If variant conflicts remain, select a verified retained version explicitly. Restore any missing original dependencies first. See [Export and command line](export.md).
