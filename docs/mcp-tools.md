# NanoVideo MCP tool guide

English · [简体中文](mcp-tools.zh-CN.md)

First [connect and register a local client](mcp.md). This version has 48 tools and 49 `apply_edits` operations. For other versions use `tools/list` and the target desktop's `capabilities`. JSON examples show `tools/call` arguments or their `operations` array. Substitute IDs, revisions and paths from your session.

## Edit two title lines together

1. Find the project by full path with `list_projects` and note `instanceId`, `windowId`, `projectId` and `revision`. Read `get_creation_requirements` first and again on changes. Requirements describe content preferences only.
2. Confirm with `list_timelines` and `list_clips` that both text clips belong to the same production. Editing a shared opening source affects both productions. For one occurrence check the outer clip's `instancePath` and overridable fields first.
3. Pass these arguments to `apply_edits`. Inspect `changed`, `affectedIds` and ordered `results`. Preflight returns false for `committed` and leaves the workbench, history and files unchanged.

```json
{
  "projectId": "ac2e0d4e-a393-47b2-b0fb-a54e8c712623",
  "expectedRevision": 18,
  "requestId": "c649eb1a-e03a-44dc-95bb-12fbf351e995",
  "scope": { "kind": "timeline", "timelineId": "c66627e0-ea50-4ad3-8738-42b829bec542" },
  "dryRun": true,
  "operations": [
    { "op": "text_set", "clipId": "277ff75f-9fd3-4be8-85b0-f34a93900a51", "text": "夜航" },
    { "op": "text_set", "clipId": "864256d0-93dd-4a64-af2f-1bddc78ff3b9", "text": "潮声渐远" }
  ]
}
```

4. Confirm revision is still 18, set `dryRun` to `false` and submit with a fresh `requestId`. Record `editId` only for `committed=true`. If content changed, reread and preflight again. Temporary object IDs from preflight cannot carry into another request.
5. Both titles share one timeline history entry. Call `get_history` with the same `scope`. Verify `undo.editId` still matches, then call `undo` with current `expectedRevision`, fresh `requestId` and `expectedEditId`. Check `redo.editId` similarly before redoing. If someone edited between calls, stop at the current history position.
6. Check the workbench and call `project_save`. This timeline batch changes only the working copy. Source material or text style changes write the asset file while other unsaved timeline edits remain in the workbench. See below for disk effects of import, reconnection and structural commands.

## Project sessions and jobs

| Tool | Call and result |
| --- | --- |
| `list_projects` | No arguments. Returns online instances, welcome windows, sessions and capabilities. Distinguish namesakes by path and session ID |
| `get_creation_requirements` | No arguments. Read local preferences Markdown and revision. Reread when `requirementsRevision` changes |
| `list_jobs` | Current client's jobs, filtered by `projectId`, `requestId` or `state`. Specify `instanceId` to disambiguate desktops |
| `get_job` | Pass `jobId` for stage, progress, cancellation eligibility, success result or structured error |
| `cancel_job` | Pass `jobId` and fresh `requestId`. Check `accepted` and poll through completion |
| `project_create` | Pass `instanceId`, `mode`, `parentDirectory` and `name`. Optional `template` accepts a library name or registered path. Creates a new project folder under the parent |
| `project_open` | Pass `instanceId`, `mode` and `path` for project or standalone timeline. Check missing media first and pass `openWithoutMedia=true` only after confirming offline opening |
| `project_activate` | Activate an existing workbench with `projectId`. Focus leaves other requests' targets unchanged |
| `timeline_activate` | Switch productions with `timelineId`. Other queries and edits can address inactive timelines directly |
| `project_save` | Save applied content and check `savedRevision` and `hasUnsavedChanges` |
| `project_save_as` | Pass `parentDirectory` and `name`. The copy takes over the window. Rediscover the session and content IDs |
| `project_close` | Close the project, returning to welcome after the last. The old session stops accepting new edits |

- Remove `masterAudio` from old `project_create` requests. Passing it returns `invalid_arguments` before any files are created. Queries omit `masterId`. To add sound, call `import_media` and then `apply_edits` with `clip_insert`, using `track_add` first if necessary.
- `mode=new` opens another window. For `mode=current` specify `windowId`. Replacing a workbench also requires the old project's `projectId` and `expectedRevision`. For closing and replacement, `unsavedChanges` defaults to `cancel`. Choose `save` or `discard` only with confirmed user intent.
- Use a new UUID as `requestId` for changes, preflight, output and cancellation. Writes and output on open projects require the latest `expectedRevision`. Project activation and job cancellation require no project revision. Retry the same request with its original ID and complete original arguments.
- Long job receipts give `jobId`. States can progress through `queued`, `running` and `committing` to `succeeded`, `failed` or `cancelled`. Disconnects leave accepted jobs running. Once committing, check actual results. Even after successful `get_job`, inspect the job's own `state` and `error`.

## Query the working copy

Pass `projectId` to these tools. Paged queries default to 100 results and accept `limit` from 1 to 500. Pass the previous `nextCursor` as `cursor` with unchanged target and filters. Restart at page one after a revision change.

| Tool | Target and filters | Paged |
| --- | --- | --- |
| `get_project` | Active production, project version, revision, drafts, unsaved and external changes | No |
| `list_assets` | Filter by `folderId` or project directory `folder`, `recursive`, `kind`, `missing` and `query` | Yes |
| `list_asset_folders` | Same filters for folders. Specifying a parent defaults to immediate children | Yes |
| `get_asset` | `assetId` or `path` for type, logical location, offline status, dependency warnings and subclips | No |
| `read_asset` | `assetId` or `path` for working-copy text, JSON or bytes | Byte chunks |
| `get_media_info` | `assetId` or `path` for dimensions, duration, frame rate, audio streams, sample rate and more | No |
| `list_dependencies` | `assetId` or `path` for recursive dependencies by default. `recursive=false` returns direct dependencies only. Keeps unresolved IDs | Yes |
| `list_unused_assets` | Same filters as `list_assets`. Candidates lack registered references but scripts may still use them dynamically | Yes |
| `get_asset_selection` | Current Project panel `assetIds`, `activeAssetId` and `activeFolderId` | No |
| `list_references` | One of `assetId`, `resourceId`, `timelineId`, `graphId`, `componentId` or `effectId` for direct and nested references including built-in graphs, component attachments and drivers | Yes |
| `list_timelines` | Timeline files, active state, precompositions and variant relationships | Yes |
| `get_timeline` | `timelineId` for canvas, rate, track hierarchy, markers, alignment marker ID and export configuration | No |
| `get_timeline_blackboard` | `timelineId` for ordered variables, defaults, visibility, public field names and binding addresses | No |
| `list_clips` | `timelineId`, optionally `trackId` and intersecting seconds `[start, end)` | Yes |
| `get_clip` | `timelineId` and `clipId` for source range, transitions, effects, components and links. `componentStack` gives content type, stage, instance ID and dependency state | No |
| `list_component_types` | Built-ins and static C# declarations. Pass `timelineId` with `hostId` for host-specific `canAttach` and reasons | Yes |
| `get_properties` | `objectId`, plus `timelineId` for instances, `instancePath` for nested instances or `graphId` for graph nodes. Optional `field` and `time` | Yes |
| `list_keyframes` | `timelineId`, `objectId`, `field` and optional `instancePath`, `timeDomain` | Yes |
| `list_graphs` | Filter by `kind` and check read-only state | Yes |
| `get_graph` | `graphId` for nodes, ports, wiring and diagnostics. Published input `field` and output `output` work directly for instance edits | No |
| `list_node_types` | `graphId` for available built-ins, existing scripts and compatible graph references. Shader graph `stage` filters include `vertex`, `pixel`, `compute` and function output `subgraph` | Yes |
| `list_connection_targets` | `graphId`, `nodeId`, `port` and optional `isOutput` for compatible endpoints and occupied inputs | Yes |

### Find, read and locate assets

`query` supports names, double-quoted phrases, type `t:`, extension `ext:`, path `path:`, ID `guid:` and direct dependency `ref:`. Positive types match any, other conditions all apply. Prefix exclusions with `-`. For example, `t:image t:video path:Assets/Intro -t:missing` finds images and videos in that directory without missing warnings. `missing=true` checks only unavailable assets themselves. `t:missing` includes missing dependencies too.

For single assets use either `assetId` or `path`. Paths must be registered logical `Assets/…` project paths. Query embedded assets by ID. Reads use the applied working copy and exclude unapplied code drafts. Raw audio and video bytes are unavailable.

`read_asset` defaults to `format="text"`, returning `text`. Request `format="json"` for `json`. For binary assets or text exceeding local response capacity use `format="base64"` to read `data` with `count` of 1–65536 bytes. Start at `offset=0`. Pass `nextOffset` as `offset` along with the previous content `version` until `nextOffset` disappears. On `asset_version_conflict` discard collected chunks and restart.

Navigation requires `projectId`, latest `expectedRevision` and fresh `requestId`. Retry with identical arguments. These commands add no project history.

- `ping_asset` briefly highlights by ID or path in Project. It clears filters and expands folders if needed, preserving Inspector and Timeline selections.
- `select_assets` takes an `assetIds` array to select and inspect assets. An empty array clears selection.
- `open_asset` opens an editor, timeline, folder or source monitor by ID or path. Scripts accept a one-based `line`. Files without dedicated editors appear in Inspector.

## Editing and history

`apply_edits`, `get_history`, `undo` and `redo` require `scope`. Use `{"kind":"timeline","timelineId":"…"}` for timelines and `{"kind":"project"}` for shared assets, graphs and structural changes. Keep batches within one production and separate project operations. Any failed step prevents the entire commit. Errors give zero-based `operationIndex`, `op`, `ids` and `reason` for diagnosis. Creation operations such as adding tracks, inserting clips or attaching components can supply a non-UUID `tempId`. Subsequent batch operations can substitute that string for the object ID. Read committed IDs from `tempIds`.

### 49 batch operations

| Category | `operations[].op` | Checks |
| --- | --- | --- |
| Tracks | `track_add`, `track_update`, `track_move`, `track_remove` | Supply `name` when creating, optionally `parentId`, `index` and group type. Unlock separately first. Removing a nonempty track lists clips, effects, components and children |
| Production | `timeline_configure` | Change `width`, `height`, `frameRate` and `range`. Use rational rates such as `{"numerator":30000,"denominator":1001}` |
| Clips | `clip_insert`, `clip_move`, `clip_trim`, `clip_split`, `clip_delete` | Insert with `trackId` and `start`, `assetId` for media. Placement modes are `place`, `insert` and `overwrite`. Split at `time` and read `rightId` |
| Container and content | `clip_empty_add`, `content_replace` | Empty clips take `trackId`, `start` and `duration`. Replace with `clipId` and `kind`. Use `empty` to clear primary content |
| Suspended precomposition overrides | `override_restore`, `override_discard` | Pass `clipId` and `overrideId`. For a new destination also supply compatible `objectId`, `field` and `instancePath` |
| Masks | `mask_set` | Pass `clipId` and `enabled`. `true` creates or reenables an Inspector-disabled mask and `false` deletes it. Set `kind` to `rectangle`, `ellipse` or `path` when enabling. Use `inverted` to invert and `property_set` for size, position and feathering |
| Suspended generators | `generator_discard` | Pass `clipId` and `generatorId` to discard. Restore with `content_replace` |
| Text | `text_set` | Change `text` on `clipId` only. Use `property_set` with an instance path for a single precomposition instance |
| Markers | `marker_set`, `marker_remove` | Address by `markerId`. New markers take name and start, range markers also duration. Use `alignment=true` on a point to select the timeline's alignment marker. Clear it with `alignment=false` |
| Blackboard | `variable_add`, `variable_update`, `variable_remove`, `variable_bind`, `variable_unbind`, `variable_reset` | Edit the definition in the source timeline. Reset inputs in the parent timeline by composition `clipId` |
| Transitions | `transition_apply`, `transition_set`, `transition_remove` | Automatic placement uses `clipId`, `time` and `graphId`. Specify cuts with `leftId` and `rightId`. Pass `duration` for a two-clip transition and verify existing transitions by `transitionId` |
| Effects | `effect_attach`, `effect_reorder`, `effect_remove` | Pass `hostId`. Attach with `graphId` or `materialId`, reorder with `effectId` and `destinationId`, remove by instance ID |
| Components | `component_attach`, `component_set`, `component_rebind`, `component_reorder`, `component_remove` | Pass `hostId`. Attach a built-in `type`, existing `graphId` or `scriptId`. Other operations use `componentId`, plus `destinationId` for reorder. Attachment grants no execution rights |
| Properties | `property_set` | Supply `objectId`, `field` and `mode`. Write one of `value`, `text` or `assetId` according to type. Omit values to inherit |
| Keys | `key_set`, `key_move`, `key_remove` | Create with `time` and `value`. Confirm original `oldTime` when updating or moving. Remove by `time` |
| Bindings | `binding_set`, `binding_remove` | Number drivers use property `source`, constant `value` or `controllerId` with `output`. Update or remove by `bindingId`. Effect music inputs take `controllerId` directly, textures take `assetId` |
| Graph files | `graph_add`, `graph_extract` | Project scope. Create with `name` and `kind`, substituting `sourceGraphId` for `kind` to copy. Extract with `name`, `graphId` and `nodeIds`. Both accept `folderId` |
| Nodes | `node_add`, `node_update`, `node_remove` | Project scope with `graphId`. Check node type, public inputs and permissions. Add with `kind`, then use `nodeId` |
| Edges | `edge_connect`, `edge_disconnect` | Describe edges with `from`, `output`, `to` and `input`. To replace occupied inputs supply `replace=true` and the complete old edge as `expected`. Disconnect requires an exact match |

Read `operation` from `list_component_types` first. `Transform` exists automatically and uses `property_set`. Primary content shares the `ContentComponent` slot. Check `canReplace` before `content_replace`. Masks use `mask_set`. Ordinary effects and C# components use `component_attach`. `node_update.values` accepts three- and four-channel arrays on handwritten shader and subgraph nodes. Disconnect occupied ports before writing.

### Reuse a timeline as an overlay

Insert the child on an upper track with `clip_insert`, `kind="composition"` and `compositionId`. Set `streams="videoOnly"` for a silent overlay. The default includes sound. To align a point in the child with a cut, read the child's `alignmentMarkerId` and matching marker from `get_timeline`. Use `start = cutSeconds - (marker.start - range.start - sourceInSeconds) / speed`. Check that the point falls inside the trimmed clip and the calculated start is nonnegative.

On the child timeline, add a variable from an Inspector field and reuse it on another target. Replace both example IDs with actual text clip IDs.

```json
[
  { "op": "variable_add", "name": "Caption", "tempId": "title", "objectId": "106d7476-6fea-46ca-9246-9e224dca2cc6", "field": "Content" },
  { "op": "variable_bind", "variableId": "title", "objectId": "87ce8daa-d8da-47db-aa2c-cd148d77f92c", "field": "Content" }
]
```

- To declare a variable without a target, supply `name`, `kind` and a default. Use `value` for `number`, `vector2`, `vector3`, `vector4`, `color` (unsigned ARGB), `boolean` and `enum` (supply `choices` and a name or zero-based index). Use `text` for `string`, or `assetId` for `font` and `asset`. For assets also specify `assetKind` as `image`, `video`, `audio` or `midi`. Variables are public by default.
- Pass `variableId` to `variable_update` to change the name, default, `isPublic` or zero-based `index`. Type changes require a matching default. Remove uses before deleting or changing types. A bound property reports `boundVariableId` and is read-only. Use `variable_unbind` with the original `objectId`, `field` and any `instancePath` to recover the original edit.
- In the parent timeline, use the composition clip ID as `objectId` and copy `field` from `get_timeline_blackboard.variables` for a public variable. Read `get_properties` for the current override, key and driver support. Apply `property_set`, `key_set` or `binding_set` directly to that clip. For deeper nesting, bind each intermediate input to a public variable in its own timeline. `property_set` with `mode="inherit"` and no value restores a single manual default. `variable_reset` with `clipId` clears all input values, keys, drivers, bakes and parent bindings for that instance while preserving its other components.

Replacing the composition keeps its inputs in `get_clip.suspendedOverrides` with `isInput=true`. To restore them, use `content_replace` with the original `compositionId`. Only regular property overrides support `override_restore`.

### Text, position animation and transitions

To create a two-second title at frame 0, add per-character movement and set an entrance, put this array in timeline-scoped `operations`. Get a transition graph ID with `list_graphs` and `kind=transition`.

```json
[
  { "op": "track_add", "name": "标题", "tempId": "track" },
  { "op": "clip_empty_add", "trackId": "track", "start": { "frame": 0 }, "duration": { "seconds": 2 }, "tempId": "title" },
  { "op": "content_replace", "clipId": "title", "kind": "text", "text": "夜航" },
  { "op": "component_attach", "hostId": "title", "type": "TextMotion", "tempId": "motion" },
  { "op": "property_set", "objectId": "motion", "field": "Amplitude", "value": [0, -24] },
  { "op": "transition_apply", "clipId": "title", "time": { "localSeconds": 0 },
    "graphId": "22778a29-2a3c-4704-8f24-3ee9949d0684", "duration": { "seconds": 0.4 } }
]
```

- `content_replace` preserves clip ID, position and duration. Supply `assetId` for `movie`, `image`, `audio` or `midi`, `kind=generator` with `graphId` for generator graphs and `kind=composition` with `compositionId` for precompositions. `detachAudio=true` keeps original video audio. For short sources `extendSource` indicates last-frame hold and silence beyond the end. When setting `text` again, omit the `text` field to preserve body and style.
- Compatible replacement graphs preserve generator instances and parameters. Incompatible ports or content type changes suspend edited generators. `get_clip.suspendedGenerators` retains full instances and `list_references` marks references `suspended=true`. Restore through `content_replace` with `kind=generator` and suspended `generatorId`, omitting `graphId`.
- Replacing a precomposition suspends existing overrides. `list_clips` returns `suspendedOverrideCount`. `get_clip` lists original composition, property address, edits and `overrideId` in `suspendedOverrides`. Set `includeOverrideTargets=true` for `canRestore` and `compatibleTargets`. After switching back, use `override_restore` for the original address. To rebind, use the candidate's `objectId`, `field` and `instancePath` starting at this clip. Existing local overrides on the target roll back the batch. Discard confirmed unwanted entries with `override_discard`.
- `component_set` accepts `enabled`. Primary content uses the clip ID for `componentId`. Set transform properties on the clip via `property_set`. Effects may specify local `start` and `duration` and, where supported, `local` to switch spaces. Reorder only within one host, list type and stage.
- Components losing dependencies retain parameters and become disabled. Check `missingDependencies`, restore content and call `component_rebind` in dependency order. Switch scripts, graphs or materials with a compatible `scriptId`, `graphId` or `materialId`. Remove output bindings before deleting an instance.
- `transition_apply` hits boundaries within one frame by default. Pass a `tolerance` time object to adjust. Adjacent pictures favor two-clip transitions. Existing transitions match their whole overlap. Isolated starts and ends create entrances and exits. `placement` returns `cut`, `entrance` or `exit`. `tempId` maps to the editable `effectId`.

### Graph files, parameters and materials

1. `graph_add` creates `filter`, `generator`, `transition`, `property`, `script`, `vfx` and `shader` graphs. Read compatible graphs with `list_node_types`, then add an instance via `node_add` with `kind=Subgraph` and `definitionId`. Publish multiple results through `GraphOutput`. `graph_extract` converts selected nodes to a same-kind graph. Existing `subgraph` and `shaderSubgraph` types remain readable and referenceable. To edit built-in nodes, make a project-scoped copy with `graph_add` and `sourceGraphId`, preserving input port IDs and external references. Attach or rebind by permanent ID in a separate timeline batch. For one occurrence use the original graph and instance fields.
2. `get_graph.inputs[].field` gives instance parameter names. Call `property_set` with instance `objectId`, `field` and numeric or array `value`, or `assetId` for textures and other assets. Reset via `mode=inherit`. Connect property and event graph outputs with `binding_set`, using component instance ID for `controllerId` and `get_graph.outputs[]` for `output`. Add a zero-based `channel` for one channel.
3. Publish shader inputs with `node_add`, `kind=GraphInput`, `label` and `portType`. Numbers or vectors accept `defaultValue`. `shaderSettings` supports `name`, `group`, `widget` and scalar `minimum` and `maximum`. Function nodes may select a project shader entry with `scriptId` and `function` in `shaderSettings`. After nodes and connections are added, the batch checks graph interfaces and compilation.
4. Assign a picture's main material via the clip `ContentMaterial` reference or unique `ContentMaterial` component. Stack effects with `MaterialEffect` or `effect_attach` and `materialId`. Particle `VisualEffect` can reference both `graphId` and `materialId`. Check exact names and write access with `get_properties`.

### Time and instances

Give one coordinate per time object. `{"frame":30}` addresses zero-based production frame 30. `{"seconds":1.001}` uses production seconds. Where clip coordinates are supported, use `localSeconds` or `sourceSeconds` with known source range and speed. At 30000/1001 fps, frame 30 and 1.001 seconds coincide. Single-frame export counts from the export range instead.

`instancePath` lists composition clip IDs from outside in. `objectId` targets the inner object. 2D and 3D vector components share key times with independent curves. This operation refines an existing key's X while preserving Y. An occupied destination yields `key_conflict`.

```json
{
  "op": "key_set",
  "objectId": "277ff75f-9fd3-4be8-85b0-f34a93900a51",
  "field": "Position",
  "oldTime": { "frame": 60 },
  "time": { "frame": 60 },
  "component": "x",
  "value": 15
}
```

Use `get_properties` for `semantic`, `axes` and `animatable`. Supply 3D values as `[1, 2, 3]` or `{"x":1,"y":2,"z":3}`. For full vectors set `interpolationZ`, `inTangentZ` and `outTangentZ`. For one axis use `component="z"`, scalar `value` and unsuffixed interpolation and tangent fields. Inserting one axis preserves other axes' paths. Channel mismatches reject the batch without dropping Z.

`field="LayoutSize"` takes width and height in pixels, each at least 1. Edit independently with `component="width"` or `component="height"`, or `x` and `y`. Four-channel vectors and colors accept static values. `drivable` indicates binding support.

### The same texture slot

First use `get_properties` to check the actual field name, `acceptedTypes`, `assetId`, `inheritedFrom`, `isOverride`, `writable` and `readOnlyReason`. Ordinary textures accept available images and video in this project. Inputs controlled through other channels reject direct asset assignment. Inspector drops, pickers and clients share reference validation.

| Goal | Scope and target | `property_set` arguments |
| --- | --- | --- |
| Change one effect | Timeline effect instance ID with `instancePath` as needed | `field="Textures.pattern"`, `mode="override"`, `assetId`. Even the same source value creates a local override |
| Restore source texture | Same instance and field | `mode="inherit"`. Receipt returns effective texture ID and inheritance source |
| Edit source material | Project-scoped `.nvmat` asset ID | `mode="shared"` and `assetId`. Preflight first. Existing overrides remain unchanged |

`pattern` is the sample material's slot name. Use complete queried field names for graph inputs and component references too. Never substitute display labels or matching filenames for IDs.

## File operations and delivery

| Tool | Effects and checks |
| --- | --- |
| `import_media` | Pass `path` or nonempty `paths`, optionally `folderId`. Files are copied into project `Assets/`. Place clips through a separate timeline edit |
| `relink_media` | Pass `assetId` and new `path`. Import into the project, preserve asset ID and check existing clip ranges |
| `timeline_create` | Pass `name` and optionally `folderId`. Create an independent timeline file and keep the current production active |
| `timeline_duplicate` | Pass `timelineId`, `name` and `mode=independent` or `linked`. Check shared definitions and media before deciding whether to activate |
| `list_output_versions` | Pass `timelineId` for paginated retained IDs, availability, dependencies and script authorization requirements |
| `render_frame` | Pass `timelineId`, integer `frame` from export range start and absolute `outputPath` for a new PNG |
| `export_video` | Pass `timelineId` and absolute `outputPath` for a new MP4. Job-only `options` include `codec`, `encodeMode`, `decodeMode` and `copyCompatibleAudio` |

The first four are background jobs supporting `dryRun`. Creating or duplicating timelines saves the project. Resolve other unsaved edits first. Import and reconnection record separate project history. Check conflicts before undoing operations on changed or newly referenced files.

Output accepts an optional full `versionId`. `frozenRevision` identifies the working copy revision frozen for this run. Retained content follows `versionId`. Check `verified`, `width`, `height`, `frameCount`, `durationSeconds`, `hasAudio`, `codec`, actual backend and `warnings`. With `version_retention_failed` output has already been published. Check the existing file first. Preview scale leaves delivery dimensions intact. See [Full-size rendering and verification](export.md).

## Recover from failures

| State or error | Next step |
| --- | --- |
| Lost request, `request_conflict`, `result_unknown` | Query jobs by original request ID or retry identically. Changed arguments require a new ID. Desktop receipts last 24 hours. After expiry or process exit inspect project and disk before repeating |
| `target_ambiguous`, `project_not_open`, `revision_conflict`, `history_conflict`, `stale_cursor` | Rediscover instance, session, revision or history head or restart pagination, preserving intervening manual work |
| `pending_draft`, `project_busy`, `external_changes`, `unsaved_changes` | Check drafts, jobs, external files and unsaved edits in the workbench |
| `track_locked`, `track_not_empty`, `invalid_reference`, `read_only`, `port_occupied`, `graph_cycle` | Use error location and object to inspect parent tracks, target types, existing edges and dependencies. Correct and preflight the batch again |
| `output_exists`, `script_untrusted`, `missing_dependency`, `version_conflict` | Choose a fresh path, review code on desktop, restore dependencies, resolve relevant variant conflicts or choose an available retained version |
| `recovery_required` | Preserve project and recovery directory, then follow the steps below |

### Interrupted writes

Write plans stage new files and originals under project `.nv-write-<UUID>/`. `recovery.json` records source, destination, backup and file digests. `pending.json` records target scope before publication. If another program rewrites a committed file, rollback preserves external content and recoverable originals. Further writes overlapping that batch are blocked.

1. Pause writes. Keep a project copy and the complete `recoveryDirectory`. Inspect `committedPaths`, `restoredPaths` and `remainingPaths`. After abrupt interruption the manifest may contain only a plan. Check every target.
2. Compare disk content with old and new digests and `.old` backups. Save any third version separately and decide manually which to keep. Check assets, matching `.meta` files, timelines, graphs and project manifest together. Never automate moves or deletion from diagnostic files.
3. Once consistent, move the complete recovery directory outside the project, reopen and check files and references. Use the latest session and revision for subsequent operations.

See [rollback tests](../Tests/NanoVideo.Application.Tests/ProjectWritePlanTests.cs), [integration tests](../Tests/NanoVideo.Desktop.Ui.Tests/McpNightVoyageTests.cs) and [release verification commands](mcp.md#isolated-startup-and-release-verification).
