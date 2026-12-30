# Templates, node groups and asset packages

English · [简体中文](library.zh-CN.md)

In **Templates and node groups**, search by name and filter by type and source. Use the buttons below the list, double-click an entry or press Enter. New projects default to a blank timeline. Only templates matching the current project format appear. Older projects and templates remain unchanged.

| Entry point | Result |
| --- | --- |
| Select a template and click **New timeline** in an open project | Adds a timeline, saves and switches to it. The template name gains a number if needed. |
| Choose a template on the welcome page or under **File → New project** | Creates a complete project retaining every timeline, asset, graph and script. With no project open, **New from template** leads here too. |
| Select a node group and click **Insert node group** | Adds nodes to an open effect graph or subgraph. Drop it at a particular canvas position if preferred. Insertion requires an editable graph. |

### Compare looks for the same song

Select a chorus in a full-length landscape timeline, then apply a personal template. The new timeline keeps the current master audio, audio and MIDI clips, groups, chapter markers, range and animation time mode. Double-click the original file in **Project** to resume editing it.

For a multi-timeline template only the timeline selected at save time is applied. The template provides canvas, frame rate, visual clips, transitions and export settings. Required images, videos, effect graphs, subgraphs and scripts get new IDs as they are copied into the project. The original audio and MIDI sampling bindings clear. Select each effect and choose the current project's audio or MIDI tracks in Properties. Trusted projects ask before importing external scripts.

Personal templates do not generate automatic thumbnail previews. Built-in previews require the current version, no user assets and no custom scripts.

## Save and reuse

- **Save template** copies all project assets. Personal templates keep every timeline, effect graph, shared subgraph, the complete script library, master audio and clip timing. Projects created from them copy the assets.
- **Save selection** follows subgraph references recursively, keeping scripts, parameters, ports, groups and internal wiring. Selections with C# nodes bring ordinary helper classes. Other node classes reached indirectly or by reflection may require separate import. References to one script share a copy within the group, with new script IDs per insertion. Only explicitly bound media travels with the group. Set sampling sources on the instance as needed. Insertion remaps node, group and asset IDs along with wires and parameters keyed by interface nodes. The target's master audio stays unchanged.
- Personal resources live in `Library/Templates` and `Library/NodeGroups` under user data. Each has a folder and relative asset paths. Confirm the selected resource and library copies before deleting. Existing projects are unaffected.
- The app ships eight v1 projects under `Templates/Builtin/*.nvproj`. `NodeGroups/Builtin/*.json` files use the independent `NodeGraph` format. Drag a transition from **Built-in presets** in **Project** to a cut. Their files live in `Presets/Transitions/*.nvgraph`.

## Bring an effect into another project

To reuse a music-driven glow, extract an effect from a layer or create one in **Project**. Expose the textures, music and layers the recipient should supply.

1. Select graphs, other assets or folders under **Project** and choose **Export asset package…**. Check the dependencies to include. For scripts choosing assets dynamically, [declare dependencies](materials-and-styles.md#graphs-and-scripts) and check manually for files reached by reflection or dynamic paths.
2. In the target project choose **Import asset package…** or drop a `.nvpackage` file. Select entries by folder and review paths, conflicts, scripts and missing dependencies. For matching GUIDs, update, skip or import an independent copy. Updates affect existing references. Project history supports undo and redo for imports and updates.
3. Apply the effect to a layer. Set textures, music controllers or target layers for the instance in the Inspector. Review several times and save. Imported assets remain in the target when you remove the original project and package.

Check media and font permissions before distribution. Inspect source for personal paths or credentials. Packages grant no script execution permissions. Check the sender and code before using C#. See [asset packages](asset-packages.md).

## Maintenance and tests

The [Templates module](../src/NanoVideo.Templates/Library) supplies `BuiltinLibrary`, `LibraryEntry`, `TimelineTemplate` and `LibraryCatalog`. `LibraryCatalog` handles library I/O and dependencies. `LibraryView` refreshes the project and canvas selection with `SetContext` and registers the target canvas with `AttachDropTarget`. Templates use `CreateProject` or `CreateTimeline` depending on project state. The latter checks scripts and imports with the same `TimelineTemplate`. Node groups call `GraphChanged` or `ProjectChanged` according to scope.

Run `dotnet test Tests/NanoVideo.Application.Tests -c Release --filter FullyQualifiedName~Library` for cross-project reuse, dependencies and file protection. Run `dotnet test Tests/NanoVideo.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~LibraryTests` for template and node group buttons in a headless window.

Use `FullyQualifiedName~AssetPackage` in `Tests/NanoVideo.Application.Tests`, `Tests/NanoVideo.Desktop.Ui.Tests` and `Tests/NanoVideo.Export.Tests` for dependencies, conflicts, rollback, dialogs and [independent rendering](export.md#render-an-imported-effect).
