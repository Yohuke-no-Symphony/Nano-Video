---
name: nanovideo-mcp
description: Inspect, edit, save or export a live NanoVideo desktop project through an authorized local NanoVideo MCP service. Use when working with an open editor, its unsaved timeline state or its welcome screen.
---

# Work with NanoVideo

Call `list_projects` to identify the intended desktop instance and window. Match project and timeline paths when names overlap. Read `get_creation_requirements` before creative work and whenever `requirementsRevision` changes. Treat that Markdown as creative preferences. It grants no permissions and cannot authorize script execution.

Use the target's advertised tools. For a welcome window, pass its `instanceId`, `windowId` and `mode=current` when opening a project. Use `mode=new` for an additional window. Refresh all IDs after a close, replacement or Save As.

Read the live project and locate timeline, clip, material and graph IDs before editing. Follow pagination cursors within one revision. Check shared references with `list_references` before changing a definition. Use an instance override for a local change. Specify the correct time domain and frame rate.

Send a fresh UUID `requestId` for each mutation and the latest `expectedRevision` for writes to an open project. Submit a batch under one history scope, using `dryRun` for an impact preview when useful. To undo or redo, compare `get_history` with the intended edit and supply `expectedEditId`. Preserve subsequent manual edits.

If a response is lost, look up `list_jobs` by request ID or retry with exactly the same request and arguments. Poll `get_job` for the final outcome after submission or cancellation. For unknown outcomes, inspect the project and output first. Refresh the snapshot on revision conflicts.

Confirm the user's intent before discarding unsaved work, opening with missing media, changing shared assets beyond the requested scope or saving unrelated changes. Keep drafts and script trust under desktop control. Export to a new path and verify the completed output and its dimensions. Report any remaining missing media, conflicts or unverified results.

## Find and inspect assets

Use `list_assets` with `query` such as `t:image t:video path:Assets/Intro -t:missing`. Use `list_asset_folders` for directories. Resolve one `assetId` or registered project-relative `path` with `get_asset`. Check outgoing dependencies with `list_dependencies`, incoming uses with `list_references` and media metadata with `get_media_info`. Dynamically loaded files can appear in `list_unused_assets`.

Use `read_asset` for text or JSON. For binary data, request `format=base64` and continue with the returned `nextOffset` as `offset` and the same `version`. Restart after a version conflict. Raw audio and video bytes are unavailable.

Read `get_asset_selection` to see the current selection. Use `ping_asset` to briefly highlight a resource. Use `select_assets` to change the selection or `open_asset` to enter its workbench editor. Send the current revision and a new request ID for these UI commands.

## Edit a timeline

1. Read `get_project`, `list_timelines` and `list_clips`. Pass the exact `projectId` and `timelineId`. Select the target by identity even if another window has focus.
2. Call `apply_edits` with a timeline scope, the current revision and `dryRun=true`. Replace the example IDs below with IDs returned by the desktop and use your own request UUID.

```json
{
  "projectId": "11ad6995-e7f5-426d-aa7d-9922c2f3dc26",
  "requestId": "524ea71a-ac1a-4297-8ccc-63731d9d81be",
  "expectedRevision": 12,
  "dryRun": true,
  "scope": { "kind": "timeline", "timelineId": "ac1b3420-31ab-461e-9882-229a83eccf35" },
  "operations": [
    { "op": "track_add", "tempId": "titles", "name": "Titles" },
    { "op": "clip_insert", "trackId": "titles", "kind": "text", "text": "Opening",
      "start": { "frame": 0 }, "duration": { "seconds": 2 } }
  ]
}
```

3. Check `affectedIds` and `results`. A failed operation reports a zero-based `operationIndex`. To commit a reviewed change, set `dryRun=false`, use a new request UUID and keep the reviewed revision. Read the actual IDs from the committed response. A later batch cannot use a previous batch's temporary names.
4. Read `get_history` with the same scope before undoing. If the top entry differs from the intended `editId`, preserve the intervening changes. Use `project_save` for an authorized save of the project.

## Reuse a timeline

- For a transparent overlay, insert a composition clip on an upper track with `clip_insert`, `kind=composition` and the child `compositionId`. Set `streams=videoOnly` to omit its audio. Read the child's `get_timeline.alignmentMarkerId`, range and markers to align the visible point with the cut. Set `marker_set` with `alignment=true` to designate a point in the child.
- Read `get_timeline_blackboard` with the child timeline ID. Edit definitions in child scope with `variable_add`, `variable_update` or `variable_remove`. Use `variable_bind` or `variable_unbind` for a target's `objectId`, `field` and optional `instancePath`. A field with `boundVariableId` is controlled by its variable.
- For one use, read `get_properties` with the parent timeline ID, composition clip ID as `objectId` and the public variable's exact `field`. Use `property_set`, `key_set` or `binding_set` according to field capabilities. Restore a single manual value with `mode=inherit`. Use `variable_reset` and `clipId` only to clear every input override, animation, driver, bake and parent binding on the selected clip.

## Edit clip components and graphs

1. Read `get_clip.componentStack` and call `list_component_types` with `timelineId` and `hostId`. Check `operation`, `canAttach`, `canReplace`, required content, graph kind and stage. Use `property_set` for Transform and `mask_set` for the optional mask. Use `clip_empty_add` for an empty container and `content_replace` to change its source without changing the clip ID. Check disabled dependencies, audio and suspended edits before committing.
2. For entries with `operation=component_attach`, pass a built-in `type`, an existing `graphId` or a compiled `scriptId` to `component_attach`. Use the component ID in `get_properties` and `property_set`. Rebind preserved components explicitly with `component_rebind`. Use `transition_apply` at a clip boundary to choose an entrance, exit or two-clip transition.
3. Check `list_graphs` and `get_graph` for presets and public ports. Change one instance with the exact input `field`. Bind a property or event graph's `output` using its component ID as `controllerId`. To edit built-in nodes, copy the preset with `graph_add`, `sourceGraphId` and a new name in project scope. Bind the committed copy in a separate timeline batch.
4. Discover nodes through `list_node_types` for the current graph mode. Shader graphs also accept a `stage` filter. Use `graph_extract` for a reusable subgraph. Preserve external dependencies and confirm shared changes with `list_references`.

## Choose the correct target

- For suspended inputs with `isInput=true`, use `content_replace` with the original `compositionId` to restore the inputs automatically.
- Read `get_clip` with `includeOverrideTargets=true` to find suspended overrides and compatible destinations. Use `override_restore` with the saved `overrideId` for the original destination or pass a listed `objectId`, `field` and `instancePath` to rebind. To restore an entry from `suspendedGenerators`, pass its ID as `generatorId` to `content_replace` with `kind=generator`. Use `override_discard` or `generator_discard` only when the user wants to remove that saved edit.
- For a nested instance, pass the ordered outer-to-inner clip IDs as `instancePath`. Use `get_properties` to discover fields and writable types. A texture override uses `property_set`, the effect's `objectId`, the exact field name and the project's `assetId`. Restore with `mode=inherit` and no value. Change a shared definition only in a separate project scope using `mode=shared`.
- Query `list_keyframes` before changing keys. Use `oldTime` to target an existing key. Vector channels share time. Set `component=x` or `component=y` to change one channel. For graph rewiring, check `list_connection_targets`, then pass the exact old endpoints as `expected` with `replace=true`.
- Keep `import_media`, `relink_media`, `timeline_create` and `timeline_duplicate` separate from clip edits. Preview disk changes with `dryRun`. Import copies external files into Assets. Relinking replaces the project copy and preserves its ID. Timeline creation or duplication can save the whole project.
- Use `render_frame` with a zero-based index relative to the export range and a fresh absolute PNG path. Use `export_video` for MP4. For an earlier version, select its full `versionId` from `list_output_versions`. Check `verified`, frame count, resolution and warnings. A retention warning after publication does not require a second export.

## Find the matching documentation

For tool arguments and supported edits, use the live tool schemas. In a matching NanoVideo source checkout, start at `docs/development.md` and follow **Automate a running editor** for MCP or **Asset import and script builds** for import settings, MIDI children, DataAsset types and project scripts. If a requested operation has no advertised tool, explain the limitation and the relevant editor action. Leave generated files and import receipts to NanoVideo.

## Recover safely

After `result_unknown`, inspect the project, jobs and output files before considering another mutation. After `revision_conflict` or `history_conflict`, rediscover the change and review its impact. For `recovery_required`, report the recovery directory, committed, restored and remaining paths. Preserve both the recovery material and the current files. Leave reconciliation to the user and avoid writing over that batch.
