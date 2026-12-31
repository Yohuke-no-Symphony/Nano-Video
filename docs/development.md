# NanoVideo developer guide

English · [简体中文](development.zh-CN.md) · [Module dependencies](architecture.md) · [Asset packages](asset-packages.md) · [Workbench panels](workbench-panels.md)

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
3. In a separate host or test, call `WithMusic` to derive a catalog and `CreateNode` to construct a node. Pass the catalog to the frame session and its child compositions. The defaults remain unchanged. See [EngineModulesTests](../Tests/NanoVideo.Export.Tests/EngineModulesTests.cs). Register shipped features in the defaults and verify the release package. Projects cannot name arbitrary assemblies to load.
4. `GraphSchedule` computes reachability, topological order and cycles over explicit and synthetic edges. `FlowProgram` determines branch, loop and demand evaluation semantics. `ComponentLifecycle` checks attachment, edits and removal. `IStatefulComponent` and `ComponentHistory` manage script and simulation state. Keep mutable state local to each instance and session. Scope compiled programs by catalog and subgraph dependencies.
5. Use [IFrameSession](../src/NanoVideo.Rendering/Sessions/IFrameSession.cs) for exact evaluation. Dispose the lease from `FrameSessionLifetime.Enter` when the request finishes. Closing cancels pending work and releases resources when the last lease returns. Interactive rate limits, caches and downsampling must preserve paused seeks and offline output.
6. Resolve project definitions before installed presets. When freezing output or saving versions, `VersionScope` captures referenced built-in VFX and transition graphs. Compare the same frame after reopening, loading a version and rendering in a separate worker. Identify shipped shaders by their complete source. Edited code still requires permission. Preview can retain the last successful build when project compilation fails. Export must report the error.

## Import all project media

- Use external paths only to read and copy the selected input. Apply the same import rules to file pickers, drops, templates, Save As, replacement and MCP. Use `AssetCatalog`, `AssetCopy` and `MediaBindingPlan`. Register existing files under `Assets/` in place or reuse their GUIDs. Validate relative paths, directory boundaries and symbolic links.
- Persist relative paths and GUIDs. Keep files, folders and their `.meta` sidecars together. Retain the GUID when locating missing media. Keep external media links, collection commands and silent external fallbacks out of the application. Linked timeline copies, shared graphs and variants remain valid within a project.
- Edit example manifests and generators directly. Project manifests use v1. Do not add migration logic for old examples. Move the originals away, reopen the project and check saved versions, variant refresh and independent export. Keep personal media, absolute paths and script permissions local.

## Transfer between projects

[Asset packages](asset-packages.md) describes the `.nvpackage` workflow and format. Use `AssetPackage.Browse` to build the selection tree and `Select` to compute roots, parent directories and dependencies. Use the shared package entry point for every asset type. Select additional assets or all C# scripts manually when static analysis cannot resolve dynamic reads.

Call `Open` and `Review` first to show destinations, conflicts, missing dependencies and affected objects. Reuse identical content when appropriate. Updates retain the target GUID and location. Skipping preserves existing files. Independent copies receive new GUIDs and consistent reference remapping. Use compatible project assets to supply excluded dependencies. Preserve the variant source, `BaseVersion`, historical objects and unmatched changes. Preview must never execute project code or inherit trust.

After confirmation, call `Prepare` to stage writes through `ProjectWritePlan`. Recheck project revisions, the archive and files before committing. Confirm external code and check for new compiler errors. Record one project history entry for the complete desktop import. Keep previous bytes for updates and check digests on undo and redo to protect external edits.

## Language and verification

Write source comments, XML documentation, template code comments and build script comments in English. Preserve localized values, script parameters and test inputs. Maintain English `name.md` and Simplified Chinese `name.zh-CN.md` together. Link the two below the title and prefer same-language links throughout. Keep examples, paths and verification data consistent. Agent instructions and skills stay in English. Update the `zh-CN`, `en-US` and `ja-JP` interface packs together and preserve format arguments.

Run from the repository root with the SDK selected by `global.json`. Prepare dependencies and native libraries following the [README](../README.md). Run affected tests before verifying the entire solution.

```sh
dotnet test Tests/NanoVideo.Core.Tests -c Release --filter FullyQualifiedName~ModuleCatalog
dotnet test Tests/NanoVideo.Export.Tests -c Release --filter FullyQualifiedName~EngineModules
dotnet test Tests/NanoVideo.Application.Tests -c Release --filter FullyQualifiedName~AssetPackage
dotnet test Tests/NanoVideo.Desktop.Ui.Tests -c Release --filter FullyQualifiedName~AssetPackage
dotnet build NanoVideo.sln -c Release
dotnet test NanoVideo.sln -c Release --no-build
```

For UI changes, verify all three languages, cancellation, conflict choices and destinations in native windows. Run [release verification](publishing.md) to check precompiled assemblies, presets and templates. Report headless tests, native windows, actual exports and unverified platforms separately.
