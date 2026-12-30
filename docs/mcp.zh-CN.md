# 在 NanoVideo 桌面版中使用 MCP

[English](mcp.md) · 简体中文

希望助手接续正在剪的时间线时，先打开 NanoVideo。助手通过本机服务读取桌面上的工程，包括已完成但尚未保存的修改。没有打开工程时，助手也可以从欢迎页新建或打开工程。

## 连接第一个客户端

1. 从欢迎页或工作台打开「偏好设置 → MCP」。确认「本机服务」显示「正在监听」。首次使用的地址是 `http://127.0.0.1:17866/mcp`，传输方式为 Streamable HTTP。
2. 按需填写「全局创作要求」。可以写上成片比例、字幕用语和应保留的手工修改。此页的改动会立即生效。多窗口同时改动时，可选择「重新加载」或「保存我的输入」。
3. 在客户端旁点「注册」。NanoVideo 写入该客户端的本机配置。若客户端刚安装，先点「重新检测」。找不到时可显示未检测到的客户端，检查其安装位置和启动 NanoVideo 时使用的环境变量。
4. 如需提供操作指引，再点「安装 Skill」。安装的 [nanovideo-mcp](../src/NanoVideo.Desktop/Automation/Skills/nanovideo-mcp/SKILL.md) 只包含说明。注册和安装可以分别进行，更新本地改过的 Skill 前会询问。
5. 让客户端重新载入配置，必要时重启它。尝试让助手列出已打开的 NanoVideo 工程并读取全局创作要求。一次工具调用成功后，偏好页显示「连接已验证」。仅列出工具不算调用成功。

`get_creation_requirements` 返回当前配置下的创作要求，`list_projects` 带有对应的 `requirementsRevision`。这个修订变化时应重新读取。要求由已注册的客户端共享，保存在本机的 `mcp-settings.json`，不会随工程分发。请勿在此填写密钥或其他敏感信息。

## 注册授予的权限

只注册你信任的本机客户端。持有有效凭据的客户端可以访问这个偏好目录下的在线 NanoVideo 实例，读取项目内容、操作工程文件和时间线、修改资产、启动输出。它可能访问多个窗口，包括刚打开的工程。具体能力和参数由 `tools/list` 及 `list_projects` 中目标实例的 `capabilities` 给出。操作示例见[工具调用指南](mcp-tools.zh-CN.md)。

- 服务仅监听 IPv4 回环地址。使用偏好页显示的原地址，随请求发送注册时生成的 Bearer 凭据。服务检查来源地址、Host 和请求中存在的 Origin。不要转发此端口，避免分享客户端配置、HTTP 请求头或包含凭据的日志。
- 每个客户端单独注册。NanoVideo 在 `mcp/clients.json` 中保留凭据摘要和注册端口，客户端配置中保存可用凭据。点「更新注册」会生成新凭据。通过客户端行的更多菜单撤销注册后，旧凭据立即失效，NanoVideo 尝试移除自己写入的条目。若客户端配置发生冲突，请核对原文件。
- 关闭「允许本机连接」会停止 HTTP 监听并保留注册记录，重新开启后可继续使用。要永久取消某个客户端的访问，请撤销该客户端的注册。撤销授权后仍需检查已经提交的任务和文件。
- 运行工程代码仍取决于桌面端的脚本信任选择。导入外部脚本、运行来自别人的工程或输出含脚本的版本前，请先审查代码。客户端、创作要求和随包 Skill 都不能代替这个决定。
- 已授权客户端可查询工作副本、读取工程内已登记的脚本与素材内容，并在目标窗口高亮、选中或打开资源。`read_asset` 不返回音视频的原始字节。详见[资源工具](mcp-tools.zh-CN.md#查找读取和定位资源)。

## 配置位置与故障排除

下表列出当前版本的客户端配置写入位置。`~` 指启动 NanoVideo 的本机用户目录。设置覆盖目录时使用绝对路径。客户端本身也要使用相同的配置目录。

| 客户端 | 默认配置文件 | 可覆盖的目录 |
| --- | --- | --- |
| ChatGPT / Codex | `~/.codex/config.toml` | `CODEX_HOME` |
| Claude Code | `~/.claude.json` | 设置 `CLAUDE_CONFIG_DIR` 后写入该目录下的 `.claude.json` |
| DeepSeek Harness Desktop | `~/.dsh/profiles/desktop/cordis.patch.yml` | `DSH_HOME` |
| DeepSeek Harness CLI / Web | `~/.dsh/profiles/web/cordis.patch.yml` | `DSH_HOME` |
| Google Antigravity | `~/.gemini/config/mcp_config.json` | 使用默认目录 |
| WorkBuddy | `~/.workbuddy/mcp.json` | 使用默认目录 |

两个 DeepSeek 配置分别注册，共用 `skills` 目录。配置文件存在同名的非托管条目、格式错误或写入期间被其他程序更改时，先解决冲突再重试。请保留原有配置和手动维护的客户端条目。

| 现象 | 建议操作 |
| --- | --- |
| 未监听或端口占用 | 选择 1 到 65535 范围内的空闲端口，按回车或移开焦点。正在运行的服务切换失败时会保留原设置。 |
| 客户端显示「端口已更改」 | 分别点「更新注册」并让客户端重载配置。复制地址只能得到 URL。 |
| `401` | 检查该客户端是否注册、配置目录是否匹配。更新注册后旧凭据不再有效。 |
| `403` | 按原样使用 `127.0.0.1` 地址。检查是否有代理改写 Host 或 Origin。 |
| 可以列出服务器，初始化请求却失败 | 先核对监听状态。使用系统代理时，把 `127.0.0.1` 和 `localhost` 加入客户端自身的直连列表。若使用 `NO_PROXY`，保留已有条目。 |
| 连接可用但某项工具缺失 | 重新查询实例能力，确认启动的是预期版本，并检查应用目录中的 `mcp` 子目录是否完整。 |

## 工程、窗口和历史

无参数启动时显示独立欢迎页。可以传入 `.nvproj` 或 `.nvtimeline` 的路径直接打开。打开失败时保留原工程，或回到欢迎页查看错误。直接打开已有窗口中的工程会激活它。关闭最后一个工程会回到欢迎页。从欢迎页退出或选择退出应用，桌面进程才会结束。相同偏好目录下的多个桌面进程共用本机服务，最后一个断开后服务短暂等待重连并释放端口。

| 标识 | 有效范围 |
| --- | --- |
| `instanceId` | 一次桌面进程运行。欢迎页也属于该实例。 |
| `windowId` | 一个欢迎窗口或工作台窗口。新建窗口与替换当前窗口使用不同的参数。 |
| `projectId` | 一次打开的工程会话。另存为、替换或关闭后重新打开都需要重新查询。 |
| `timelineId` | 工程内的目标时间线。按需显式选择，避免依赖当前选中项。 |
| `revision` | 当前工程会话的内容修订。手工编辑之后应刷新。 |
| `requestId` | 每次修改或启动任务的唯一 UUID。只在原参数原样重试时沿用。 |

创建或打开工程时传 `instanceId`。使用 `mode=new` 打开新窗口，使用 `mode=current` 时再指定 `windowId`。替换已打开工程还需要 `projectId` 和 `expectedRevision`。未保存内容默认取消关闭或替换。只有明确决定后才使用 `unsavedChanges=save` 或 `discard`。遇到 `missing_media` 时，先核对缺件列表。确认要离线打开后，用新的请求号和 `openWithoutMedia=true` 重试，然后重连缺件。

编辑前按路径、工程会话和时间线确定目标。对同一作用域的多个更改可以先用 `dryRun` 预检，再用新的请求号提交一批。撤销和重做前先读取 `get_history`，用 `expectedEditId` 指定预期历史项。窗口焦点变化不应改变命令的目标。

- `revision_conflict`、`project_not_open` 或 `target_ambiguous` 表示需要重新定位会话或读取最新内容。出现 `pending_draft` 或 `external_changes` 时，在桌面完成草稿、检查外部更改后再继续。
- 长任务返回 `jobId`。同一客户端用 `get_job` 查到终态，或用 `list_jobs` 按请求号找回任务。取消请求被接受后仍须核对终态。导出请使用未占用的新路径，并检查输出尺寸和验证结果。
- 同一请求号换参数会得到 `request_conflict`。桌面进程在线时，修改请求的回执保留 24 小时，任务记录从完成时起保留 24 小时。回执过期后原样重试会明确返回 `result_unknown` 错误，原操作不会重新执行。原进程已退出时也可能得到这个错误。先检查工程、磁盘和目标文件，再决定是否重新执行。

## 隔离启动与发布包验证

桌面、脚本编译缓存和资源库默认使用本机 `LocalApplicationData` 下的 `NanoVideo` 目录。设置 `NANOVIDEO_PREFERENCES_DIRECTORY` 为独立目录的绝对路径，可以分开偏好、最近工程、工作台布局、缓存和本机服务配置。该变量不会重定向其他应用的配置。测试注册时应同时指定临时客户端目录，并使用单独的空闲端口。

正式桌面入口负责启动 `mcp/NanoVideo.Mcp`。`--script-project`、`--export`、预览探针和导出工作进程不会自行启动 MCP 服务。需要在首次启动前指定配置时，可在新的偏好目录放置以下 `mcp-settings.json`。示例关闭监听，之后可从偏好页开启。

```json
{
  "port": 17866,
  "enabled": false,
  "creationRequirements": ""
}
```

下面的发布包验收程序会自行创建临时工程、偏好目录、客户端配置和凭据。测试专用的 .NET 启动钩子操作原生窗口，独立的 MCP SDK 客户端通过本机 HTTP 验证工程重连、跨窗口批量编辑、历史、预览和导出。发布包无需包含测试代码。测试不调用模型。

在仓库根目录按 [README](../README.zh-CN.md) 准备原生库和还原依赖。下例适用于 macOS arm64，`APP` 指向待验收的 `NanoVideo.app`，版本号须与实际发布包对应。其他平台可按相应 RID 和可执行文件路径运行基础测试。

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

macOS 装有 Codex CLI 的环境可以在最后一条命令后追加 `--codex "$(command -v codex)"`。它只对临时 `CODEX_HOME` 注册，限制该 CLI 子进程只能连接本次测试的本机端口，通过 `codex mcp list` 和 `app-server` 的 `mcpServerStatus/list` 核对工具目录。实际编辑和导出由独立 SDK 完成。验收目录保留 `steps.txt`、界面截图、`ending.png` 和 `titles.mp4`。检查退出码和记录，确认凭据撤销后访问失败、显式退出后端口释放。
