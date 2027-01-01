# NanoVideo developer guide

English · [简体中文](development.zh-CN.md) · [Module dependencies](architecture.md) · [Asset packages](asset-packages.md) · [Workbench panels](workbench-panels.md)

## Find the right workflow

| Task | Start here | Check before shipping |
| --- | --- | --- |
| Change a project file or reference | [Format baseline](#project-format-baseline), [asset lookup](asset-database.md) | [Package transfer](#transfer-between-projects), reopen and restore |
| Add an importer, DataAsset, icon or MenuItem | [Authoring examples](asset-scripts.md), [pipeline](#asset-import-and-script-builds) | [Inspector API](inspector-api.md), reimport and undo |
| Change a media setting or MIDI event | [Import settings](media.md#media-import-settings), [pipeline](#asset-import-and-script-builds) | Preview, paused seek and an independent export |
| Change compilation or IDE support | [Assembly definitions](script-projects.md#assembly-definitions-and-references), [script worker](scripting.md) | [Packaged SDK](publishing.md#private-script-sdk) and offline probe |
| Build or troubleshoot Debug output | [Environment setup](publishing.md#first-time-setup), [Debug checks](publishing.md#debug-runtime-checks) | Verify the runtime in the launch directory |
| Build or review desktop UI | [Shared controls](workbench-panels.md#shared-controls), [panel tests](workbench-panels.md#running-the-checks) | Check both headless and native interactions |
| Automate a running editor | [Desktop MCP](mcp.md), [tool contracts](mcp-tools.md) | Check the live revision and job outcome |

Keep workflow instructions in the linked guides. The developer skills [nanovideo-project-format](../.agents/skills/nanovideo-project-format/SKILL.md), [nanovideo-debug](../.agents/skills/nanovideo-debug/SKILL.md) and [nanovideo-ui](../.agents/skills/nanovideo-ui/SKILL.md) point here. Keep their entry points in sync when renaming a section.

## Choose the layer first

For a new note visualization, define its inputs, parameters and category first, then supply a drawing implementation. The editor and render session read the same descriptor. Existing projects keep their node and port identifiers when the drawing implementation changes.

| Layer | Where to add functionality | Acceptance criteria |
| --- | --- | --- |
| Engine | `Core` defines stable IDs, serialized data, vectors, frame contexts, component interfaces, graph scheduling and state history. `Compiler` accepts syntax trees and references. `Rendering` provides drawing, compositing, shader backends and frame lifecycle APIs. | These projects build independently of templates, transitions and particle presets. Tests can verify ordering, cycle detection and resource release without any product node. |
| Precompiled implementations | `Builtins` defines components, music layers, graph attachment, VFX simulation and presets. `Graph` implements ports, modes and graph languages. `Effects` draws layers and lays out scores. `Timeline` owns editing rules and `Scripting` hosts scripts. `Templates` owns templates and node groups. | Register new behavior in these modules. Keep effect names out of engine dispatch. Preserve node kinds, enum values, graph GUIDs, port IDs and input semantics. |
| Projects and hosts | `Application` owns project data, assets, versions and write transactions. `Pipeline` composes implementations and evaluates frames. `Desktop` provides the workbench, command line and desktop MCP operations. `Export.Worker` uses the same modules. | Empty projects can use built-ins without generating source files or granting permission to execute project code. Ship the workbench and worker from the same build. |

### Registration and execution

1. Define a stable name, category, ports and editing options in [MusicVisual](../src/NanoVideo.Builtins/MusicVisual.cs). Register the sample window, layout and drawing delegate in [MusicRenderer](../src/NanoVideo.Effects/Music/MusicRenderer.cs). The node palette, property editor and runtime use the same descriptor for common parameters. For new parameters, add persistence, defaults, validation and labels in all three UI languages.
2. [ModuleCatalog](../src/NanoVideo.Core/ModuleCatalog.cs) indexes registrations by module. Duplicate errors include the key and both owners. [EngineModules.LoadDefaults](../src/NanoVideo.Pipeline/EngineModules.cs) composes the default catalog at desktop, CLI and export worker startup and checks that nodes and renderers match. Direct frame sessions also receive these defaults. The desktop lists templates and node groups from the installation on demand. The MCP service routes requests to desktop instances.
3. In a separate host or test, call `WithMusic` to derive a catalog and `CreateNode` to construct a node. Pass the catalog to the frame session and its child compositions. The defaults remain unchanged. See [EngineModulesTests](../tests/NanoVideo.Export.Tests/EngineModulesTests.cs). Register shipped features in the defaults and verify the release package. Projects cannot name arbitrary assemblies to load.
4. `GraphSchedule` computes reachability, topological order and cycles over explicit and synthetic edges. `FlowProgram` determines branch, loop and demand evaluation semantics. `ComponentLifecycle` checks attachment, edits and removal. `IStatefulComponent` and `ComponentHistory` manage script and simulation state. Keep mutable state local to each instance and session. Scope compiled programs by catalog and subgraph dependencies.
5. Use [IFrameSession](../src/NanoVideo.Rendering/Sessions/IFrameSession.cs) for exact evaluation. Dispose the lease from `FrameSessionLifetime.Enter` when the request finishes. Closing cancels pending work and releases resources when the last lease returns. Interactive rate limits, caches and downsampling must preserve paused seeks and offline output.
6. Resolve project definitions before installed presets. When freezing output or saving versions, `VersionScope` captures referenced built-in VFX and transition graphs. Compare the same frame after reopening, loading a version and rendering in a separate worker. Identify shipped shaders by their complete source. Edited code still requires permission. Preview can retain the last successful build when project compilation fails. Export must report the error.

## Project format baseline

Before changing serialized data, compare [ProjectDocument.CURRENT_VERSION](../src/NanoVideo.Core/Projects/ProjectDocument.cs), the reader and fixtures with the nearest reachable release on this branch. Check exact four-part tags against the [release rules](publishing.md#versions-and-installers). Include beta releases. Confirm missing history or tags before dropping compatibility.

```sh
git rev-parse --is-shallow-repository
git tag --merged HEAD --list 'rel/beta/*' 'rel/stable/*'
```

The pre-release baseline is v1. Update experimental examples and bundled resources directly. Preserve user originals. Compatible additions keep the format number. For incompatible changes to a released format, group migrations in the same development cycle under one new format number. Version the application, worker protocols and rebuildable caches independently. Verify round trips, snapshot restore, templates, node groups, CLI and worker input.

## Import all project media

- Use external paths only to read and copy the selected input. Apply the same import rules to file pickers, drops, templates, Save As, replacement and MCP. Use `AssetCatalog`, `AssetCopy` and `MediaBindingPlan`. Register existing files under `Assets/` in place or reuse their GUIDs. Validate relative paths, directory boundaries and symbolic links.
- Persist relative paths and GUIDs. Keep files, folders and their `.meta` sidecars together. Retain the GUID when locating missing media. Keep external media links, collection commands and silent external fallbacks out of the application. Linked timeline copies, shared graphs and variants remain valid within a project.
- Edit example manifests and generators directly. Project manifests use v1. Do not add migration logic for old examples. Move the originals away, reopen the project and check saved versions, variant refresh and independent export. Keep personal media, absolute paths and script permissions local.

## Asset import and script builds

### Follow an import from disk to output

1. [Refresh](../src/NanoVideo.Desktop/Studio/StudioController.AssetRefresh.cs) calls `ProjectWritePlan.PrepareRefresh`. [AssetScan](../src/NanoVideo.Application/Projects/AssetScan.cs) reconciles files with their GUIDs, media settings and scripted import profiles. Workbenches for the same project show [indexing progress](../src/NanoVideo.Desktop/Tasks/RefreshOverlay.axaml) and suspend edits. Allow cancellation before commit. Recheck the active file and pending code edits before applying the plan.
2. [Import scheduling](../src/NanoVideo.Desktop/Studio/StudioController.Imports.cs) starts cancellable background preparation and maps a child reimport to its parent. A new request supersedes the old one. Apply results to the current document, preserving unrelated edits. Discard results after a project or trust change. Script compilation has a separate activity indicator.
3. [MediaImporter](../src/NanoVideo.Pipeline/Import/MediaImporter.cs) prepares image levels, optional video proxies, audio and MIDI events. Keep interactive proxies out of exact output. Test image size, sampling and transparent edges on a paused frame and an export. Check channel selection, gain and resampling on the exported mix. See [media settings](media.md#media-import-settings) for defaults.
4. [ProjectImports](../src/NanoVideo.Pipeline/Import/ProjectImports.cs) runs trusted C# importers and builds the MIDI score. The receipt in `Caches/Imported/` records outputs and dependencies. Check the source, settings, importer ID and version, script build and declared dependency hashes on reuse. [ImportBatch.Apply](../src/NanoVideo.Pipeline/Import/ImportBatch.cs) replaces successful output sets per parent. A failure leaves the previous set available and reports diagnostics. Use `AssetDisk.Resolve` to map the reserved logical paths `Assets/.nvimport-*` to immutable files in `Caches/Imported/Objects/`. Change the parent or importer to regenerate the files.
5. [AssetImportStore](../src/NanoVideo.Pipeline/Import/AssetImportStore.cs) maintains one record per asset GUID in `Caches/AssetDatabase/`. It verifies source and `.meta` hashes, import settings, importer recipes and derived files. A new generation invalidates dependent records, including cycles. [AssetImportIndex](../src/NanoVideo.Pipeline/Import/AssetImportIndex.cs) reuses editing references on open when the document inputs match. Exports and package checks resolve their own inputs. Only a completed project scan can reclaim removed records and unshared products.
6. [AssetCatalog.ResolvePlayback](../src/NanoVideo.Application/Projects/AssetCatalog.cs) can select a same-kind main output while file operations retain the original bytes. [VersionExport.FreezeAsync](../src/NanoVideo.Pipeline/Versions/VersionExport.cs) refreshes current outputs before queueing and checks failures affecting referenced children. A historical export uses its frozen outputs even after the importer changes.

### Keep asset references stable

- **MIDI and JSON.** A `.mid` or `.midi` produces a read-only `EventScoreAsset` under the reserved key `score`. Filter tracks or channels, transpose or scale velocity on the parent. Preserve tempo, time signatures and source group identity. For hand-arranged notes, extract a separate editable `.nvasset` and point the consumer at it. Extraction creates an independent copy. A `.json` file is a `TextAsset`. No companion JSON file is required.
- **Custom outputs.** Follow the [importer example](asset-scripts.md#import-a-custom-extension). Register a new extension or use `Preprocess = true` for an existing one. Declare dependencies, emit keyed media or data children and select the main object. [AssetOrigin](../src/NanoVideo.Core/Projects/AssetOrigin.cs) derives the child ID from the parent GUID and local key. Preserve both when renaming. Use `GetSubAssets` and typed references to [select a child](asset-database.md#resolve-a-generated-child). Test an independent package copy with remapped references.
- **Configuration and commands.** Define runtime `DataAsset` types with stable type and field IDs. Keep editor code in an editor assembly. Follow the [palette and menu examples](asset-scripts.md) for type icons, instance overrides, validation, ordering and shortcuts. Trace [data editing](../src/NanoVideo.Desktop/Studio/StudioController.DataAssets.cs), [icon lookup](../src/NanoVideo.Desktop/Assets/AssetIcons.cs) and [menu dispatch](../src/NanoVideo.Desktop/Studio/StudioController.ScriptMenus.cs) together. Verify the tree, grid, Create menu, reference picker and Inspector.

### Diagnose a script build

[ProjectScripts.CompileProject](../src/NanoVideo.Scripting/ProjectScripts.Assemblies.cs) groups source snapshots by assembly, resolves declared libraries and waits for dependencies. Independent groups can compile in parallel. A cache hit reuses the DLL, Portable PDB and registration data from `Caches/ScriptAssemblies/`. Pass the owning project directory via `ProjectFile.CacheProjectDirectory` for queued builds. A miss starts a [compiler process](../src/NanoVideo.Scripting/ScriptCompilerProcess.cs). [ScriptSdk](../src/NanoVideo.Scripting/ScriptSdk.cs) invokes MSBuild with host-supplied inputs and references. The generated IDE solution is for editing. Adding a NuGet reference there does not change the build.

Publication fetches the complete SDK for the target host and verifies its digest. The [offline probe](publishing.md#private-script-sdk) compiles and executes a fresh project with an empty PATH. Cold builds pay process startup costs. Compare cold builds, repeated builds and a change to one leaf assembly separately. Check `FromCache` and `RebuiltAssemblies` before attributing latency to compilation. The [execution worker](../src/NanoVideo.Scripting/ScriptWorkerClient.cs) loads compiled code after trust is granted. A trusted preview can keep its last successful build until a replacement prepares and evaluates the current frame. Fix errors affecting the target before exporting. Runtime snapshots exclude editor-only assemblies.

### Run focused checks

Prepare the matching native runtime first. Run the relevant groups below, then follow the [workbench checks](workbench-panels.md#running-the-checks) for UI changes.

```sh
dotnet test tests/NanoVideo.Application.Tests -c Release --filter FullyQualifiedName~ImportMetadataTests
dotnet test tests/NanoVideo.Media.Tests -c Release --filter FullyQualifiedName~MediaImportAudioTests
dotnet test tests/NanoVideo.Scripting.Tests -c Release --filter "FullyQualifiedName~ScriptAssemblyTests|FullyQualifiedName~ScriptExtensionTests"
dotnet test tests/NanoVideo.Export.Tests -c Release --filter "FullyQualifiedName~MediaImportTests|FullyQualifiedName~ProjectImportTests|FullyQualifiedName~ScriptedAssetPackageTests|FullyQualifiedName~VersionExportTests"
dotnet test tests/NanoVideo.Desktop.Ui.Tests -c Release --filter "FullyQualifiedName~DataAssetUiTests|FullyQualifiedName~ImportRefreshTests|FullyQualifiedName~IdeSyncTests"
```

## Transfer between projects

[Asset packages](asset-packages.md) describes the `.nvpackage` workflow and format. Use `AssetPackage.Browse` to build the selection tree and `Select` to compute roots, parent directories and dependencies. Use the shared package entry point for every asset type. Select additional assets or all C# scripts manually when static analysis cannot resolve dynamic reads.

Call `Open` and `Review` first to show destinations, conflicts, missing dependencies and affected objects. Reuse identical content when appropriate. Updates retain the target GUID and location. Skipping preserves existing files. Independent copies receive new GUIDs and consistent reference remapping. Use compatible project assets to supply excluded dependencies. Preserve the variant source, `BaseVersion`, historical objects and unmatched changes. Preview must never execute project code or inherit trust.

After confirmation, call `Prepare` to stage writes through `ProjectWritePlan`. Recheck project revisions, the archive and files before committing. Confirm external code and check for new compiler errors. Record one project history entry for the complete desktop import. Keep previous bytes for updates and check digests on undo and redo to protect external edits.

## Language and verification

Write source comments, XML documentation, template code comments and build script comments in English. Preserve localized values, script parameters and test inputs. Maintain English `name.md` and Simplified Chinese `name.zh-CN.md` together. Link the two below the title and prefer same-language links throughout. Keep examples, paths and verification data consistent. Agent instructions and skills stay in English. Update the `zh-CN`, `en-US` and `ja-JP` interface packs together and preserve format arguments.

Run from the repository root with the SDK selected by `global.json`. Prepare dependencies and native libraries following the [README](../README.md). Run affected tests before verifying the entire solution.

```sh
dotnet test tests/NanoVideo.Core.Tests -c Release --filter FullyQualifiedName~ModuleCatalog
dotnet test tests/NanoVideo.Export.Tests -c Release --filter FullyQualifiedName~EngineModules
dotnet test tests/NanoVideo.Application.Tests -c Release --filter FullyQualifiedName~AssetPackage
dotnet test tests/NanoVideo.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~AssetPackage
dotnet build NanoVideo.sln -c Release
dotnet test NanoVideo.sln -c Release --no-build
```

For UI changes, verify all three languages, cancellation, conflict choices and destinations in native windows. Run [release verification](publishing.md) to check precompiled assemblies, presets and templates. Report headless tests, native windows, actual exports and unverified platforms separately.
