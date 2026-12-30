# Templates, node groups and asset packages

English · [简体中文](library.zh-CN.md)

In **Templates and node groups**, search by name and filter by type and source. Use the buttons below the list, double-click an entry or press Enter. New projects default to a blank timeline. Only templates matching the current project format appear. Older projects and templates remain unchanged.

| Entry point | Result |
| --- | --- |
| Select a template and click **New timeline** in an open project | Adds a timeline, saves and switches to it. The template name gains a number if needed. |
| Choose a template on the welcome page or under **File → New project** | Creates a complete project retaining every timeline, asset, graph and script. With no project open, **New from template** leads here too. |
| Select a node group and click **Insert node group** | Adds nodes to an open effect graph or subgraph. Drop it at a particular canvas position if preferred. Insertion requires an editable graph. |

### Apply a template as an independent timeline

Categories in **New project** start collapsed. Expand **Video effects** to choose from [two openers and two transition templates](../Templates/README.md) or **Music visualization** to browse the eight bundled visualizers. In an open project, applying a template always creates a separate timeline. The current timeline keeps its clips, markers and selection. For example, applying a silent template to a project with a soundtrack leaves the new timeline silent.

The copy starts from the timeline selected when the template was saved. It keeps that timeline’s canvas, frame rate, tracks, audio and MIDI clips, transitions, markers, range, animation timing, export settings and explicit sampling bindings. Nested compositions and referenced assets get new IDs. Unbound inputs stay unbound. Trusted projects ask before importing external scripts.

Automatic thumbnails are available only for built-in templates in the current format without user assets or custom scripts. Built-in templates can set `PreviewSeconds` to choose the frame in whole seconds. The default is 8.

## Install and categorize templates

The default template folder is `~/Library/Application Support/NanoVideo/Library/Templates` on macOS and `%LOCALAPPDATA%\NanoVideo\Library\Templates` on Windows. If you [set a custom user data directory](mcp.md), use its `Library/Templates` subfolder.

1. Extract or copy a complete v1 project into the template folder. Give each template its own folder with the same name as the project file, for example `Library/Templates/冬日/冬日.nvproj`. Keep `Assets/` and the `.meta` files. Use real directories and files without symbolic links.
2. A template with a category is ready to use. To categorize your own template, add the following optional fields to the root object of the copied `.nvproj`, keeping the existing project fields.
3. Reopen **New project** and expand **Video effects → 片头 → 冬季** to select **冬日**. This example uses Chinese labels for Openers and Winter. You can use any language for custom labels and the hint. Repeat these steps to add more templates without changing the application.

```json
{
  "TemplateCategory": ["VideoEffects", "片头", "冬季"],
  "TemplateOrder": 30,
  "TemplateHint": "替换镜头 A，再修改片头标题。"
}
```

- `TemplateCategory` also accepts `"VideoEffects/片头/冬季"`. The top-level keys `VideoEffects` and `MusicVisualization` use localized labels. Custom names appear as written, including custom top-level categories. Templates without a category stay at the root.
- Built-in and personal templates sharing a full path appear together. Identically named subcategories under different parents remain separate. Opening a preselected template expands only its branch.
- `TemplateOrder` sorts sibling templates by ascending integer value, with unspecified values last. Each subcategory uses the lowest order among its templates. Personal templates display `TemplateHint` as plain text.
- These fields belong to the catalog. Projects created from templates omit them. Personal templates do not render a preview frame automatically.

## Save and reuse

- **Save template** copies all project assets. Personal templates keep every timeline, effect graph, shared subgraph, the complete script library and clip timing. Projects created from them copy the assets.
- **Save selection** follows subgraph references recursively, keeping scripts, parameters, ports, groups and internal wiring. Selections with C# nodes bring ordinary helper classes. Other node classes reached indirectly or by reflection may require separate import. References to one script share a copy within the group, with new script IDs per insertion. Only explicitly bound media travels with the group. Set sampling sources on the instance as needed. Insertion remaps node, group and asset IDs along with wires and parameters keyed by interface nodes.
- Personal resources live in `Library/Templates` and `Library/NodeGroups` under user data. Each has a folder and relative asset paths. Confirm the selected resource and library copies before deleting. Existing projects are unaffected.
- The app ships twelve v1 projects under `Templates/Builtin/*.nvproj`. `NodeGroups/Builtin/*.json` files use the independent `NodeGraph` format. Drag a transition from **Built-in presets** in **Project** to a cut. Their files live in `Presets/Transitions/*.nvgraph`.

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
