# Finding, reading and locating project assets in scripts

English · [简体中文](asset-database.zh-CN.md)

To find a timeline clip's source, read `EditorClip.AssetId` and use the same GUID for queries and highlighting. Frame rendering uses the read-only catalog in the frame or component context. External automation clients can use `list_assets`, `read_asset` and `ping_asset` in [MCP tools](mcp-tools.md).

See [data assets, importers and editor menus](asset-scripts.md) to author typed configuration files and extend importing, menus and inspectors.

## Choose an entry point

| Script entry | Read access | Workbench interaction |
| --- | --- | --- |
| `[EditorTool]` method `Plan(snapshot, selection)` | `snapshot.AssetDatabase` | `snapshot.Editor` requests highlighting, selection or opening. Return an `EditorChangeSet` for review |
| `IInspectorEditor.Build(ui)` | `ui.AssetDatabase` | Use `ui.Editor` or submit field changes only after `ui.Button(...)` returns `true` |
| Nodes, live components and simulation | `frame.AssetDatabase` or `context.AssetDatabase` during component preparation | `frame.PingObject(id)` displays only in interactive preview. Simulation steps, history warm-up and export leave the workbench untouched |

All three use the same [AssetReader](../src/NanoVideo.Core/Assets/AssetReader.cs) API. The catalog reflects the applied working copy, including unsaved designs. Unapplied drafts in the built-in code editor are excluded. Queries neither refresh files nor create missing `.meta` files. Use the normal asset refresh process for external edits.

## Locate a selected clip's source

Save this file as `Assets/LocateSource.cs`. Select an image, audio or video clip, open Code → Project Editor Tools and run the tool named `素材/定位源文件` (Locate Source). The console reports the filename and direct reference count. Project briefly highlights the asset while Inspector keeps showing the clip.

```csharp
using System.Linq;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[EditorTool("素材/定位源文件")]
public sealed class LocateSource
{
    public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
    {
        var selected = snapshot.Clips.FirstOrDefault(clip =>
            selection.ClipIds.Contains(clip.Id) && clip.AssetId.HasValue);
        var db = snapshot.AssetDatabase;
        if (selected?.AssetId is { } id && db.GetAssetInfo(id) is { } asset)
        {
            Debug.Log($"{asset.Name} · {db.GetReferences(id).Length} 个直接引用");
            snapshot.Editor.PingObject(id);
        }
        return EditorChangeSet.Empty(snapshot);
    }
}
```

`selection.TrackId`, `ClipIds` and `Time` describe the timeline selection. `AssetIds`, `ActiveAssetId` and `ActiveFolderId` describe the Project selection. `snapshot.Assets` retains the media list. Use `snapshot.AssetDatabase` for folders, graphs, scripts and other project files.

- `PingObject(id)` only highlights the target. The panel may expand folders or clear filters for visibility.
- `SelectObject(id)` and `SelectObjects(ids)` change the Project selection. Pass a nonempty collection for multiple selection.
- `OpenAsset(id)` opens the asset in the workbench. For scripts and includes, `OpenAsset(id, line)` jumps to a one-based line number.
- `RevealInFinder(id)` requests that the system file manager reveal an existing physical file.

For a query or highlight alone, return `EditorChangeSet.Empty(snapshot)` to avoid a review dialog and undo entry. If changes accompany the request, the host processes navigation only after confirmation and a successful edit. Switching projects, revoking trust or changing script versions invalidates pending requests.

## Query folders and references

Here `db` means the `AssetDatabase` from any entry point. Logical paths start with `Assets/` and use forward slashes. Embedded objects may have no path, so look them up by GUID. Keep the matching `.meta` when moving a file within a project and store GUIDs for lasting references.

| Goal | Call |
| --- | --- |
| Recursively find images and video under a folder | `db.FindAssets("t:image t:video -t:missing", ["Assets/Intro"])` |
| Look up one object | `db.GetAssetInfo(id)` or `db.GetAssetInfo("Assets/Intro/title.png")` |
| Convert paths and GUIDs | `db.AssetPathToGUID(path)` returns `Guid.Empty` on a miss. `db.GUIDToAssetPath(id)` and `db.GetAssetPath(id)` may return `null` |
| Check folders and paths | `IsValidFolder(path)`, `GetSubFolders(path)`, `GetAllAssetPaths()`, `AssetPathExists(path)`, `GetMainAssetTypeAtPath(path)` |
| Find dependencies and reverse references | `GetDependencies(id)` defaults to recursive and `GetReferences(id)` to direct. Both accept `recursive`, deduplicate and exclude the starting object |
| Locate individual uses | `GetUsages(id)` returns file, object, property and available IDs such as track and clip. `GetSubclips(id)` returns source ranges |
| Diagnose missing or unused assets | `GetMissingDependencies(id)` checks recursively. `FindUnusedAssets()` lists candidates without registered references. Dynamic scripts may still use them |
| Compare content changes | `GetAssetDependencyHash(id)` hashes the asset and its dependencies and may read files |

`FindAssets` returns `Guid[]`. Name matching ignores case and supports double-quoted phrases and parent directory names. Positive `t:` filters form a union. All other conditions must match. Combine `ext:json`, `path:Assets/Data`, `guid:<GUID>` and `ref:<GUID>`, prefixing exclusions with `-`. `ref:` finds direct dependents. `t:missing` includes missing assets and objects with missing direct references. `t:audio` filters by file type. Check `HasAudio` for video soundtracks.

### Find editable rig assets

Expand a `.nvrig` or `.nvcontroller` in Project. Each editable child has its own GUID and a logical name with an extension. Query `db.GetSubAssets(parentId)` or `db.FindAssets("t:subasset ext:nvanim")`. Use `db.LoadAsset<RigAnimation>(id)` for a motion or a fixed pose. Keep the GUID when binding an individual child. The physical file returned by `db.GUIDToAssetPath(id)` belongs to its parent. Moving or renaming the parent preserves these references.

### Resolve a generated child

For `Assets/Theme.mid`, use `db.AssetPathToGUID(path)` for the source ID. Expand it with `db.GetSubAssets(parentId)`. The built-in event score has `LocalKey == "score"`. To read that score in the default import, use `db.TryLoadAsset<EventScoreAsset>(path, out var score)`.

| Intent | Lookup |
| --- | --- |
| Show the file and all its outputs | `db.LoadAllAssetsAtPath(path)` returns the source first, then its children. |
| Find the selected main object | `db.GetMainAssetAtPath(path)` returns the output marked `IsMainOutput`, otherwise the source. Typed lookups by path prefer a compatible main output. |
| Bind one of several outputs of the same type | Find the child by `ParentAssetId` and `LocalKey`, then store `db.GetReference<T>(child.Id)`. `db.GUIDToAssetPath(child.Id)` returns the parent path, so a path alone cannot identify that child. |

After reimport, look up the stored ID again. A display-name change keeps it. A changed output key creates a new ID. See the [import lifecycle](development.md#asset-import-and-script-builds) and [round-trip tests](../Tests/NanoVideo.Export.Tests/ProjectImportTests.cs).

## Read content

- **Typed objects** use `db.LoadAsset<MaterialAsset>(id)`, `db.LoadAssetAtPath<TextStyleAsset>(path)` or `db.TryLoadAsset<ScriptAsset>(id, out var script)`. Supported types include `AssetInfo`, `AssetFolder`, `ProjectAsset`, `AssetMediaInfo`, `TimelineDocument`, `GraphAsset`, `ScriptAsset`, `MaterialAsset`, `TextStyleAsset` and `ProjectResource`. Mutating returned objects leaves the project unchanged.
- **Typed references** come from `db.GetReference<MaterialAsset>(id)` as `AssetRef<MaterialAsset>`. Call `reference.Load(db)` as needed. Unregistered or mistyped references have `Id` set to `Guid.Empty`. Across snapshots, resolve again in the target catalog.
- **Text and data** use `ReadAllText`, `ReadAllLines` or `ReadJson<T>`, for example `db.ReadJson<double[]>("Assets/Data/weights.json")`. Use read methods for plain text. Only some project formats retain source text in `ProjectResource.Source`.
- **On-demand binary reads** use `GetFileSize(id)` for bytes and `ReadBytes(id, offset, count)` for a zero-based offset. A short read is possible at EOF. For large files, seek and read in chunks with `using var stream = db.OpenRead(id);`. `ReadAllBytes` allocates the whole array. Audio and video raw bytes are unavailable.
- **Media** queries use `GetMediaInfo(id)` for `DurationSeconds`, `Width`, `Height`, `HasAudio`, `HasVideo`, `FrameRate`, `SampleRate` and `Channels`. Video reports rotated display dimensions and average frame rate. Still images report dimensions and MIDI or scores report duration. Unavailable numeric fields are zero.

Frame nodes create an instance at each evaluation. Read recurring configuration during component preparation or cache parsed data per reader with `ConditionalWeakTable<AssetReader, T>`. A project or asset version change gives the new reader its own configuration. Global caches keyed by path or GUID alone can reuse stale content.

### Character motions and controllers

Both [character motion formats](rig-animation.md) appear as `AssetType.DataAsset`. Check `AssetInfo.DataType` to distinguish `RigAnimation.TYPE_ID` from `RigAnimator.TYPE_ID`. Use `t:DataAsset` for both, `t:RigAnimator` for controllers or `ext:nvanim` for motions. The `t:file` and `t:Resource` filters still include these files.

| Goal | Call |
| --- | --- |
| Find and load a controller | `db.FindAssets<RigAnimator>()`, then `db.LoadAsset<RigAnimator>(id)` |
| Read a state's motion, including legacy files | `db.LoadAsset<RigAnimation>(state.AnimationId)` |
| Read the type, data and optional icon | `db.LoadAsset<DataAssetDocument>(id)` |
| Inspect the original source text | `db.LoadAsset<ProjectResource>(id)?.Source` |

Use `NanoVideo.Core.Projects` for the motion types and `NanoVideo.Core.Assets` for the catalog and `DataAssetDocument`. Loading by type handles both direct legacy JSON and the current wrapper. A controller's direct dependencies include its source rig and the motions from every state.

## Share bindings between components and inspectors

Save these files as `Assets/ImageWidth.cs` and `Assets/ImageWidthInspector.cs`. Bind a project image to the image input. The component queries dimensions by GUID and the Inspector button highlights the same GUID. Field lookup uses the declared ID `source`.

```csharp
using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[AddComponentMenu("素材/图片宽度")]
public sealed class ImageWidth
{
    [Input("source", "图片", ObjectKind = ComponentObjectKind.Image)]
    public Guid Source { get; set; }

    [Output("width", "宽度")]
    public double Width { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        Width = Source == Guid.Empty ? 0 : frame.AssetDatabase.GetMediaInfo(Source).Width;
    }
}
```

```csharp
using System;
using NanoVideo.Scripting;

[CustomEditor(typeof(ImageWidth))]
public sealed class ImageWidthInspector : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Default();
        var id = ui.GetReference("source");
        if (id != Guid.Empty && ui.AssetDatabase.GetAssetInfo(id) is { } item &&
            ui.Button("locate", $"定位 {item.Name}"))
        {
            ui.Editor.PingObject(id);
        }
    }
}
```

Buttons may also propose binding changes with `ui.SetReference(key, id)` and `ui.ClearReference(key)`. The host validates field scope, read-only state and object type. Avoid navigation during layout construction. See the [Inspector API](inspector-api.md).

For large tables or custom resources, implement [IComponentPreparation](scripting.md#component-preparation-and-disposal). In `Prepare(context)`, get bindings from `context.Objects`, read and parse with `context.AssetDatabase` and return a disposable read-only object. Reuse it through `inputs.Resources` during evaluation. Binding or snapshot changes trigger preparation again. Simulation `Initialize` and `Advance` can also read `frame.AssetDatabase`.

## Propose and review writes

Save the tool as `Assets/MissingReport.cs` and run `素材/生成缺失项清单` (Generate Missing Asset Report). `GenerateUniqueAssetPath` suggests a free path in the current catalog. Request highlighting with the GUID returned by `CreateAsset`. The physical file only exists at that GUID after successful confirmation.

```csharp
using System;
using System.Linq;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

[EditorTool("素材/生成缺失项清单")]
public sealed class MissingReport
{
    public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
    {
        var db = snapshot.AssetDatabase;
        var rows = db.FindAssets("t:missing").Select(id => $"{id} {db.GetAssetInfo(id)?.Name}");
        var path = db.GenerateUniqueAssetPath("Assets/Missing.txt");
        var changes = snapshot.CreateChangeSet();
        var report = changes.Assets.CreateAsset(path, string.Join(Environment.NewLine, rows));
        snapshot.Editor.PingObject(report);
        return changes.Build();
    }
}
```

`changes.Assets` supports `CreateFolder(parent, name)`, `CreateAsset(path, text)`, `SaveText(id, text)`, `Move(id, path)`, `Copy(id, path)` and `Delete(id)`. A proposal can create a directory and then add files there. Process each existing source object once per batch. Submit asset and timeline operations separately.

Existing file operations require available, registered `ProjectResource` objects. Moves and copies must preserve extensions. Text writes support `.txt`, `.csv`, `.tsv`, `.json`, `.xml`, `.dat`, `.hlsli`, `.nvmat` and `.nvstyle`. Fonts and `.bin` files allow only move, copy and delete. JSON must be valid and cannot create scores through this API. Materials and text styles require embedded IDs matching their asset IDs. Scripts, timelines, graphs and media have dedicated editing workflows.

The host checks destination paths, naming collisions, metadata and references, then shows the proposed operations and text. Referenced files are protected against deletion. Moves that would break script paths or includes are rejected. Rerun the tool after working copy or disk conflicts before confirmation. Confirmation records one project history entry for the batch. Cancellation discards the proposal. C# workers run with the current user's permissions. Review governs proposals through this API only and cannot reverse file or network actions performed directly by scripts.

## Preview, freezing and errors

Export needs to know what runtime scripts will read. Freezing traces recognizable constant GUIDs, project paths, helper calls and fixed searches from active methods including `Evaluate`, `Prepare`, `Initialize` and `Advance`. For paths assembled from external configuration, dynamic lookups or runtime file selection, declare dependencies on separate comment lines in the entry script. Substitute a real project GUID or folder as needed.

```csharp
// @resource b8c16ef0-2aab-454c-b74c-4e1d1e2fca25
// @resource-folder Assets/Data
```

A folder declaration collects files recursively. Broader declarations increase frozen content. Frozen versions retain the logical query catalog but collect files by dependency. **Finding a GUID in the catalog does not guarantee that the version includes its content.** Dynamic reads of absent files fail. Add a declaration and freeze again. Old versions never fall back to current project files of the same name.

The host creates read-only sessions through [AssetDatabase.Open](../src/NanoVideo.Application/Projects/AssetDatabase.Index.cs). The workbench and pipeline use [ScriptAssetsSession.Create](../src/NanoVideo.Pipeline/ScriptAssetsSession.cs) to inject media probing and frozen catalogs. Standalone hosts can pass a runtime catalog to `new ScriptWorkerClient(reader)` or `assets: reader` to `PlanAsync` and `InspectAsync`. Generated script projects reference Core, Builtins and Scripting.

The worker receives a catalog when switching snapshots and requests content by GUID and byte range in chunks of up to 64 KiB. It caches media information, lengths and content digests within a snapshot. Never carry readers, open streams or edit requests into another project session. Reads and script execution share a timeout.

`GetAssetInfo` returns `null` on a miss. `LoadAsset<T>` returns `null` for missing or mistyped objects. Use `TryLoadAsset<T>` for optional assets. Handle exceptions for unavailable files, invalid formats or expired snapshots. For worker failures check `ScriptResult.Success` and `Diagnostics`, then compare script, file and line number with [console logs](scripting.md#runtime-logs). Discard incomplete results after cancellation or timeout.
