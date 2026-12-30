# Use MCP with NanoVideo desktop

English · [简体中文](mcp.zh-CN.md)

Open NanoVideo first for an assistant to continue editing a timeline. The local service reads open desktop projects, including applied but unsaved changes. With no project open, an assistant can also create or open one from the welcome page.

## Connect your first client

1. Open Preferences → MCP from the welcome page or workbench. Check that Local Service is listening. The initial address is `http://127.0.0.1:17866/mcp` over Streamable HTTP.
2. Optionally enter global creative requirements, such as aspect ratio, subtitle wording or manual edits to preserve. Changes apply immediately. Concurrent window edits offer Reload or Save My Input.
3. Click Register beside a client. NanoVideo writes to its local configuration. Redetect newly installed clients first. If missing, show undetected clients and check installation paths and the environment used to launch NanoVideo.
4. For operating guidance, click Install Skill. The [nanovideo-mcp](../src/NanoVideo.Desktop/Automation/Skills/nanovideo-mcp/SKILL.md) Skill contains instructions only. Registration and installation are independent. Updating a locally modified Skill prompts first.
5. Reload client configuration or restart the client. Ask the assistant to list open NanoVideo projects and read global creative requirements. A successful tool call marks the connection verified in Preferences. Merely listing tools does not count.

`get_creation_requirements` returns the current requirements. `list_projects` includes their `requirementsRevision`. Read again after a revision change. Registered clients share requirements stored locally in `mcp-settings.json`, outside project distribution. Keep keys and other sensitive information out of this field.

## Permissions granted by registration

Register only trusted local clients. A valid credential allows access to online NanoVideo instances using this preferences directory. Clients can read project content, operate on project files and timelines, modify assets and start output. Access may cover several windows, including newly opened projects. Check `tools/list` and the target instance's `capabilities` in `list_projects` for actual capabilities and arguments. See the [tool guide](mcp-tools.md).

- The service listens only on IPv4 loopback. Use the exact address in Preferences and send the Bearer credential generated at registration. The service checks source address, Host and any Origin header. Avoid port forwarding, sharing client configuration, HTTP headers or logs containing credentials.
- Register each client separately. NanoVideo stores a credential digest and registered port in `mcp/clients.json`. Client configuration holds the usable credential. Update Registration creates a fresh credential. Revoking via the client row's menu invalidates old credentials immediately. NanoVideo attempts to remove its entries. Check the original configuration if conflicts arise.
- Turning off Allow Local Connections stops HTTP and keeps registration records for reuse. Revoke individual registrations for permanent removal. Check submitted jobs and files after revocation.
- Desktop script trust still governs execution of project code. Review code before importing scripts, running another person's project or exporting a scripted version. Clients, creative requirements and the bundled Skill cannot authorize this.
- Authorized clients can query the working copy, read registered scripts and asset contents and highlight, select or open assets in the target window. `read_asset` excludes raw audio and video bytes. See [asset tools](mcp-tools.md#find-read-and-locate-assets).

## Configuration and troubleshooting

These are the current client configuration locations. `~` means the local home directory of the user who launched NanoVideo. Use absolute override directories and ensure the client uses the same configuration directory.

| Client | Default file | Directory override |
| --- | --- | --- |
| ChatGPT / Codex | `~/.codex/config.toml` | `CODEX_HOME` |
| Claude Code | `~/.claude.json` | `CLAUDE_CONFIG_DIR` puts `.claude.json` inside that directory |
| DeepSeek Harness Desktop | `~/.dsh/profiles/desktop/cordis.patch.yml` | `DSH_HOME` |
| DeepSeek Harness CLI / Web | `~/.dsh/profiles/web/cordis.patch.yml` | `DSH_HOME` |
| Google Antigravity | `~/.gemini/config/mcp_config.json` | Default directory |
| WorkBuddy | `~/.workbuddy/mcp.json` | Default directory |

DeepSeek profiles register separately and share a `skills` directory. Resolve conflicts before retrying if configuration has unmanaged namesakes, malformed data or concurrent changes during writes. Preserve existing settings and manually maintained entries.

| Symptom | Action |
| --- | --- |
| Stopped listener or occupied port | Pick a free port from 1 to 65535, then press Enter or leave the field. A running service retains old settings when switching fails |
| Client reports a port change | Update each registration and reload client configuration. Copy Address gives only the URL |
| `401` | Check registration and matching configuration directories. Updating registration invalidates old credentials |
| `403` | Use `127.0.0.1` exactly. Check whether a proxy rewrites Host or Origin |
| Server listed but initialization fails | Check listening status. For system proxies add `127.0.0.1` and `localhost` to the client's bypass list. Preserve existing `NO_PROXY` entries |
| Connected but tool missing | Query instance capabilities again, check the running version and verify the app's `mcp` subdirectory is complete |

## Projects, windows and history

Launching without arguments opens a standalone welcome page. Pass a `.nvproj` or `.nvtimeline` path to open directly. Failure keeps the previous project or returns to the welcome page with an error. Opening an already open project activates its window. Closing the last project returns to welcome. Exit from welcome or quit the app to end the desktop process. Desktop processes sharing preferences use one local service. After the last disconnect it waits briefly for reconnections, then releases the port.

| Identifier | Lifetime or scope |
| --- | --- |
| `instanceId` | One desktop process run, including welcome |
| `windowId` | One welcome or workbench window. Opening a new window and replacing one require different arguments |
| `projectId` | One open project session. Rediscover after Save As, replacement or reopening |
| `timelineId` | Target timeline within the project. Specify explicitly where needed to avoid relying on selection |
| `revision` | Project session content revision. Refresh after manual edits |
| `requestId` | Unique UUID for each change or job start. Reuse only for identical retries |

Supply `instanceId` to create or open. Use `mode=new` for another window or `mode=current` with `windowId`. Replacing an open project also needs `projectId` and `expectedRevision`. Unsaved changes cancel closure or replacement by default. Choose `unsavedChanges=save` or `discard` only after an explicit decision. For `missing_media`, inspect missing files first. Once offline opening is confirmed, retry with a fresh request ID and `openWithoutMedia=true`, then reconnect missing media.

Identify targets by path, session and timeline before editing. Preflight changes within one scope with `dryRun` and submit a batch under a fresh request ID. Before undo or redo read `get_history` and supply `expectedEditId`. Window focus changes should leave command targets intact.

- For `revision_conflict`, `project_not_open` or `target_ambiguous`, rediscover the session or read the latest content. Resolve `pending_draft` or `external_changes` on desktop before proceeding.
- Long tasks return `jobId`. Poll `get_job` with the same client or recover through `list_jobs` by request ID. Check final status even after cancellation is accepted. Use a new unoccupied export path and verify dimensions and validation results.
- Reusing a request ID with changed arguments gives `request_conflict`. While the desktop is online, mutation receipts last 24 hours and job records last 24 hours after completion. Identical retries after receipt expiry return `result_unknown` without replaying the action. This error can also follow original process exit. Inspect project, disk and target files before deciding to execute again.

## Isolated startup and release verification

Desktop, compilation caches and library default to `NanoVideo` under local `LocalApplicationData`. Set `NANOVIDEO_PREFERENCES_DIRECTORY` to an absolute isolated directory for separate preferences, recent projects, layouts, caches and service configuration. Other applications' configuration stays in place. For registration tests also set temporary client directories and use a separate free port.

The regular desktop entry starts `mcp/NanoVideo.Mcp`. `--script-project`, `--export`, preview probes and export workers leave MCP startup to the desktop. For configuration before first launch, put this `mcp-settings.json` in a new preferences directory. It disables listening, which can be enabled later in Preferences.

```json
{
  "port": 17866,
  "enabled": false,
  "creationRequirements": ""
}
```

This release probe creates temporary projects, preferences, client configuration and credentials. A test-only .NET startup hook operates native windows. An independent MCP SDK client uses local HTTP to verify reconnection, cross-window batch edits, history, preview and export. Release packages need no test code and tests invoke no model.

Prepare native libraries and restore dependencies at the repository root using the [README](../README.md). For macOS arm64 set `APP` to the target `NanoVideo.app` and match the package version. For basic tests on other platforms substitute the RID and executable path.

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
native="$PWD/artifacts/native/osx-arm64/Release/"
evidence="$(mktemp -d)"
dotnet build "$ui" -c McpAcceptance --no-restore -p:NanoVideoMcpProbe=true \
  -p:Version=0.1.0-dev -p:AssemblyVersion=0.1.0.0 \
  -p:MediaRoot="$native" -p:ShaderRoot="$native"
probe="$ui/bin/McpProbe/McpAcceptance/net10.0/NanoVideo.Desktop.Ui.Tests.dll"
dotnet "$probe" "$APP/Contents/MacOS/NanoVideo.Desktop" "$evidence"
```

With Codex CLI on macOS, append `--codex "$(command -v codex)"` to the last command. It registers only in temporary `CODEX_HOME`, restricts that CLI subprocess to the local test port and checks tool discovery with `codex mcp list` and `app-server`'s `mcpServerStatus/list`. The independent SDK performs edits and export. The verification directory retains `steps.txt`, screenshots, `ending.png` and `titles.mp4`. Check exit code and logs to confirm access fails after revocation and explicit quit releases the port.
