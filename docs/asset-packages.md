# Transferring assets between projects

English · [简体中文](asset-packages.zh-CN.md)

Use a `.nvpackage` file to send selected assets and dependencies to another NanoVideo project. For example, export a title timeline together with its nested compositions, graphs, fonts and textures. After import, the recipient can remove the package and continue editing in their project. For a complete backup, keep a separate copy of the project directory. Asset packages omit workspace state and unrelated version history.

## Export

1. Select files or folders in the Project panel. Right-click and choose **Export asset package…**, or use **File → Export asset package…**. Resolve pending external changes and script drafts first.
2. Review the selection tree. Selecting a folder includes its descendants. Clear any unwanted files individually. Selecting a deeply nested file retains its parent folders. Empty folders can be selected separately. Check the count, sizes and dependency reasons. The displayed total uses selected entry lengths. Compression and additional history data affect the final archive size.
3. Leave **Include dependencies** enabled for a first transfer into an empty project. If the recipient already has some shared assets, clear those entries or turn off **Include dependencies** and review the excluded dependencies. The package still records their GUIDs, types and source project-relative paths. It creates no links back to the original project.
4. Review C# scripts. Dependency analysis can recognize many script references and helper classes. If code constructs paths at runtime, uses reflection or performs dynamic lookup, add the required data manually and consider **Include all C# scripts**. Click **Export package** and choose a `.nvpackage` file.

A package can carry timelines, graphs, audio, video, images, MIDI and event scores, fonts, text styles, materials, C#, HLSL, `.hlsli` files and other project resources. Media includes its named subclips. A graph referencing a built-in preset requires that preset in the destination engine. To customize and ship its implementation, copy the preset into the project first and make sure its users reference the project copy.

For a [layered character](rig-animation.md), include the controller and the motions referenced by all states, including muted layers. A copy remaps project GUIDs while preserving local layer and state IDs. An older package can list a `.nvanim` as `Resource`. Import recognizes it as a motion. When replacing an external dependency, match motions with motions and controllers with controllers.

Expand a rig or controller to select individual members. Selecting the parent includes its members. Selecting just `Body.nvrig/Walk.nvanim` with **Include dependencies** enabled includes the rig and the assets it needs. Other actions such as `Idle.nvanim` stay out of the package unless selected or required by another entry. If the destination already has the rig, you can exclude it and supply the existing rig during import.

## Import and resolve conflicts

In the destination project, choose **File → Import asset package…** or drop a single package. Import other media separately. In the preview, check target paths, existing users affected by updates and missing dependencies. Clear unwanted entries, then review the operation on each row.

| Situation | Suggested action | Effect |
| --- | --- | --- |
| The GUID is new to the project | Add | Keep the source GUID. When a different GUID occupies the same path, use a numbered name and leave the existing file intact. |
| GUID and content match | Reuse identical | Continue referencing the existing file. A package containing only identical entries needs no writes. |
| Same GUID, compatible type, changed content | Update | Keep the destination path and GUID. Other timelines, graphs and materials using it also see the change. |
| Leave this entry out | Skip | Preserve the current project state. If another selected entry needs this dependency, the project must already have a suitable asset. |
| Keep both versions or avoid an unsafe update | Import a copy | Create a new GUID and redirect references written in the same import to the copy. Existing users keep their references. |

- For dependencies present in the package, select the missing entries. If a dependency was excluded and is absent from the destination, select a compatible replacement in the destination project. Verify graph ports, script interfaces and media meaning. Matching types can still behave differently. If no suitable replacement exists, export the complete dependencies from the source project.
- To edit a title independently, choose **Import a copy** for its timeline and every dependency that should be isolated. Copying only a texture while reusing the material leaves the original material pointing to its original texture.
- When you copy a controller, its private masks receive new GUIDs and the copied layers point to those masks. Unselected actions and shared masks keep their existing references. Copying an individual action into the same rig assigns a fresh GUID and a numbered name. An update keeps the existing name and leaves other members untouched.
- Variants retain their source composition, last accepted baseline and historical versions used by unmatched edits. Copying updates source IDs, object mappings and recovery paths together. Supply missing source dependencies. For missing historical baselines, restore the versions in the source project before exporting again.
- **Confirming import saves pending changes in the current project.** Use project history to undo or redo an import. If the project, package or files being updated change during review, resolve the conflict and reopen the preview.

## File format and safety

`.nvpackage` uses NanoVideo's versioned ZIP format. Version 1 stores `Version`, `Files`, `External` and `Subclips` in `package.json`. File entries record the GUID, `Assets/` relative path, type, dependencies, selection flag, byte length, SHA-256 digest and any required script or media information. Ordinary payloads use project-relative paths. Folders are described in the manifest. Required variant history manifests and objects live under `versions/manifests/` and `versions/objects/` respectively. The destination writes assets and matching `.meta` files according to the import choices. NanoVideo accepts its own `.nvpackage` format. Unity `.unitypackage` files and legacy effect packages are unsupported.

An editable member has a separate ZIP entry at its logical path, with its own GUID, length and digest. The optional `SubAsset` field records `ParentId` and `Name` including the extension. The parent GUID must appear in the member's dependencies and identify an included file or an external requirement. Parent payloads omit embedded members. On import the project writer merges the selected entries into the parent file. Only that file has a `.meta` sidecar. Conflict detection and undo cover the entire parent file.

Opening a package checks its version, relative paths, duplicate entries, lengths, digests and required history. The importer verifies the archive again before staging and publishing through the project write transaction. Digests detect inconsistencies but cannot authenticate the publisher. **Review the origin and source code before importing a package containing C#.** A variant baseline can contain every C# file in the project at the time it was saved, even when the package tree contains no standalone script. The desktop prompts about external code and checks compilation. Project scripts still require separate authorization. Leave execution disabled for unreviewed code. Before sharing, inspect included media, scripts, path constants in code and historical versions and confirm that you can distribute them.

See the [asset database](asset-database.md) for asset identity and lookup. The implementation starts in [AssetPackage](../src/NanoVideo.Application/Library/AssetPackage.cs) and [AssetImportReview](../src/NanoVideo.Application/Library/AssetImportReview.cs). Regression tests cover [imports and dependencies](../Tests/NanoVideo.Application.Tests/Library/AssetPackageTests.cs), [variants and media](../Tests/NanoVideo.Application.Tests/Library/AssetPackageTimelineTests.cs), [window and undo](../Tests/NanoVideo.Desktop.Ui.Tests/AssetPackageWindowTests.cs) and [standalone export](../Tests/NanoVideo.Export.Tests/AssetPackageExportTests.cs).
