# NanoVideo 的构建与发布

[English](publishing.md) · 简体中文

在仓库根目录使用 PowerShell 7.2+。Apple 芯片 Mac 使用 `osx-arm64`，Windows x64 使用 `win-x64`。所有入口默认使用本机 RID，`-Rid` 是 `-RuntimeIdentifier` 的别名。指定其他平台或架构时，在下载、构建和创建产物前返回错误。开发、打包和验证都应在对应系统上执行。

## 首次准备开发环境

需要 Git 和原生架构的 PowerShell。macOS 14+ 需先安装 Homebrew 和 Xcode Command Line Tools，并用 `xcode-select` 选好开发工具。Windows 需先安装 Scoop 和 WinGet，使用普通用户终端。

```powershell
pwsh -NoProfile -File ./install-dependency.ps1 -Jobs 4
git lfs install --local
git lfs pull
pwsh -NoProfile -File ./build-native.ps1 -CheckEnvironment
```

只有 [install-dependency.ps1](../install-dependency.ps1) 会按需安装系统软件。它检查 [global.json](../global.json) 对应的 .NET 10.0.4xx SDK、Git LFS、CMake、Ninja 与平台编译器。Windows 使用 MinGW x64 和 7-Zip，另准备锁定的 x64 VC 运行库和所选安装器。macOS 使用 Clang、Meson、pkg-config 及系统构建工具。

[SDK 清单](../native/sdk-dependencies.json) 记录下载地址、SHA-256 和构建选项。[FFmpeg 清单](../native/ffmpeg-toolchain.json) 记录 FFmpeg 9.1 与各组件 ABI。Mac 编译共享 SDK，Windows 解压锁定的共享开发包。下载缓存位于 `.dependencies/downloads/`，安装目录为 `.dependencies/<RID>/<名称>/<版本>/`。脚本按依赖顺序检查配方和已安装文件摘要。再次运行会复用匹配的包，重新准备损坏的托管缓存。未受脚本管理的同名目录会保留并报告。

可在各入口传 `-FfmpegRoot <目录>` 指定自己的完整 SDK，目录中需有 `include`、`lib`、`bin` 和发布用的许可。脚本检查头文件、链接库、运行库、命令行工具版本、libdav1d 软解及 libx264、libx265、AAC 编码支持。指定目录无效时会直接报告，不会写入或替换它。宿主工具就绪不代表任何特定 GPU 可用。

## 原生库和托管项目

```powershell
pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug -Jobs 4
pwsh -NoProfile -File ./scripts/build.ps1 -Configuration Release
pwsh -NoProfile -File ./Tests/Build/Build.Tests.ps1
```

[build-native.ps1](../build-native.ps1) 在 `native/media` 执行 CMake、Ninja 和 CTest，默认 Release。输出位于 `artifacts/native/<RID>/<配置>/`。媒体动态库与其依赖放在根目录，`tools/` 放置 ffmpeg、ffprobe 和所需的动态库。`native-manifest.json` 记录 RID、配置、ABI、SDK 版本及文件摘要。Mac 仅重写副本的依赖路径。脚本实际调用原生入口检查 ABI 和 FFmpeg 版本。

[scripts/build.ps1](../scripts/build.ps1) 先完成原生构建，再还原、构建和测试 `NanoVideo.sln`。可传 `-Filter 'FullyQualifiedName~NanoVideo.Export.Tests'` 限定托管测试。使用 Rider 或直接执行 dotnet 命令前，请先为相同配置运行原生构建。缺少库时检查 RID、配置和安装目录，改动头文件或 SDK 后重新构建。

脚本测试在系统临时目录验证版本规则、缓存摘要、参数冲突、发布合并和清单校验。发现 makensis 时也会编译空载荷测试安装器。测试不会修改产品仓库的标签或分支。

## Debug 运行检查

使用当前仓库 `global.json` 选择的 SDK。移动仓库或更新依赖锁定文件后重新检查环境。`-CheckEnvironment` 只检查前置条件。仅修改托管代码时可复用匹配的原生产物。完整 Debug 构建与测试使用 `pwsh -NoProfile -File ./scripts/build.ps1 -Configuration Debug`。排查 Rider 或测试宿主的启动问题时，按需依次执行下列命令，先处理最早的失败。

```sh
dotnet --version
pwsh -NoProfile -File ./build-native.ps1 -CheckEnvironment
pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug
dotnet restore NanoVideo.sln
dotnet build NanoVideo.sln -c Debug --no-restore
dotnet test Tests/NanoVideo.Desktop.Ui.Tests -c Debug --no-build --filter "FullyQualifiedName~ImportRefreshTests"
dotnet run --project src/NanoVideo.Desktop -c Debug --no-build
```

1. CTest 完成后，等待原生脚本部署文件并完成 ABI 探测。核对 `artifacts/native/<RID>/Debug/native-manifest.json`、媒体和渲染库，以及带平台扩展名的 `tools/ffmpeg` 和 `tools/ffprobe`。
2. 检查桌面应用或测试宿主的**实际启动目录**。托管构建按 RID 与配置复制原生文件，修复原生产物后要重新构建使用方。桌面应用还需要导出工作进程、`mcp/` 下的代理程序与 `i18n/` 下的翻译文件。
3. 编译服务器卡住时，给托管构建加 `-m:1 -p:UseSharedCompilation=false` 重试。单独记录测试宿主或套接字启动失败和断言失败。发布包里的工程脚本构建失败时，检查[内置 SDK](#内置脚本-sdk)、安装目录的 `compiler-sdk.json` 和离线探针。即使 PATH 上有其他 SDK，安装包自身的 SDK 损坏也应明确报错。

## 本机便携包

```powershell
pwsh -NoProfile -File ./scripts/publish.ps1
```

[publish.ps1](../scripts/publish.ps1) 默认输出到 `artifacts/releases/`，包含 `NanoVideo-<RID>/`、同名 ZIP 和 `NanoVideo-<RID>.manifest.json`。可以用 `-OutputDirectory` 选择其他位置。已有目标不会被覆盖。没有发布标签也可以生成开发包。

- 主目录包含 `NanoVideo.Desktop`、`NanoVideo.Export.Worker` 和 `NanoVideo.Scripting`。脚本分别暂存自包含发布物，关闭裁剪、单文件和 AOT，逐个核对同名文件的 SHA-256 后合并，保留 Roslyn 需要的程序集。
- 本机服务 `mcp/NanoVideo.Mcp` 单独携带 ASP.NET Core 和 MCP SDK。主目录与服务目录内的 `NanoVideo.Mcp.Protocol.dll` 必须逐字节相同。主目录带有客户端配置读写依赖和 `Skills/nanovideo-mcp/SKILL.md`。验证脚本比对 Skill 源文件并运行服务的 `--version`。打包和版本探测均不会向用户的客户端注册服务。
- 默认携带 SDK 提供的 ffmpeg、ffprobe。可用 `-ToolsDirectory` 指定版本兼容的工具根目录或其 bin。产品运行时也可通过 `NANOVIDEO_FFMPEG` 和 `NANOVIDEO_FFPROBE` 显式指定工具。音频播放由 CoreAudio 或 WASAPI 完成。
- 脚本检查产品模块（含随引擎部署并自动注册的预编译内置模块）、四个入口、原生依赖、语言资源、模板、节点组和 30 个转场。12 个内置模板均使用当前工程格式。脚本进程须执行一段代码返回 1.75。随后在临时目录生成短片，隔离外部工具路径并用打包后的程序执行 `--export`，检查成片可解码且包含三帧 H.264 与 AAC。
- 根 [LICENSE](../LICENSE) 和 [第三方说明](../THIRD-PARTY-NOTICES.zh-CN.md) 随包分发。macOS 的许可放在 `NanoVideo.app/Contents/Resources`，Windows 的许可放在发布目录。自定义 SDK 的第三方组件可按 `share/licenses/<名称>/` 提供许可。发布前还应核对实际依赖和对应源代码的提供方式。

### 内置脚本 SDK

[compiler-sdk.json](../scripts/build/compiler-sdk.json) 锁定各平台完整 .NET SDK 的下载地址和 SHA-512，数据来自 [Microsoft 发布清单](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json)。升级时请在 `global.json` 允许的版本范围内同步两个架构。打包时校验并复用 `.dependencies/downloads/` 中的压缩包，在 macOS 解压到 `Contents/Resources/dotnet/`，在 Windows 解压到 `dotnet/`，随附许可证、第三方声明和 SDK 标识。macOS 对内层原生代码签名，Windows 安装器将 SDK 纳入安装和卸载清单。离线探针 `--compiler-probe` 使用空 PATH 编译新的工程，再由执行进程运行。安装时保留系统 SDK 和 PATH。

## 版本和安装包

[release.ps1](../release.ps1) 使用完整 Git 历史。正式包要求标签指向 HEAD，标签格式为 `rel/beta/x.y.z.n` 或 `rel/stable/x.y.z.n`，每段范围为 0–65534。省略 `-Tag` 时要求 HEAD 只有一个符合条件的发布标签。`-Version` 仅校验四段数字是否匹配。测试包使用显式 `-Tag` 和 `-Force`，允许标签尚未创建，拒绝指向其他提交的标签。脚本不会创建、移动或推送标签，也不会上传产物。

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.4 -Force
pwsh -NoProfile -File ./release.ps1 -Tag rel/stable/1.2.3.5 -Version 1.2.3.5
```

| 项目 | beta 示例 | stable 示例 |
| --- | --- | --- |
| 产品版本 | 1.2.3-beta.4 | 1.2.3 |
| 渠道序号 | 4 | 5 |
| 程序集版本 | 1.2.3.0 | 1.2.3.0 |
| 文件版本，假设 HEAD 可达 88 个提交 | 1.2.3.88 | 1.2.3.88 |
| macOS 短版本与构建号 | 1.2.3 与 88 | 1.2.3 与 88 |

系统构建号为 `git rev-list --count HEAD`，允许 1–65534。每次发布默认写入独立的 `artifacts/releases/<RID>/<时间戳>-<标识>/`。清单包含测试包标记、提交 SHA、发布标签、渠道、序号、构建号、依赖版本及程序、ZIP 和安装包摘要。

### macOS

Mac 生成便携 ZIP 和 DMG。动态库与内部可执行文件先签名，然后签署整个应用，检查签名和 arm64 架构。DMG 附带 Applications 链接，脚本验证镜像并只读挂载复核应用，再卸载。默认使用本机临时签名，可传 `-SigningIdentity`。脚本不执行 Apple 公证。

```sh
ditto -x -k artifacts/releases/NanoVideo-osx-arm64.zip artifacts/check-mac
codesign --verify --deep --strict artifacts/check-mac/NanoVideo.app
```

### Windows

默认安装器为 NSIS 3.11+。依赖脚本可通过 Scoop 安装，已有编译器可在安装、发布时传 `-NsisPath`。选用 Nano Installer 时需准备同套 1.x CLI 与 Windows x64 模板，支持布局 2、协议 2。未加入 PATH 时两个命令均可传 `-NanoInstallerPath`。所选编译器不可用时会中止。

```powershell
pwsh -NoProfile -File ./install-dependency.ps1 -Installer nano
pwsh -NoProfile -File ./release.ps1 -Installer nano -Tag rel/beta/1.2.3.4 -Force
```

两个安装器都以 NanoVideo 为产品标识，默认当前用户安装。交互向导显示同一份 GPLv3 并要求勾选同意。支持当前用户和所有用户范围，提供开始菜单快捷方式和可选桌面快捷方式。卸载按应用记录移除已安装文件，保留个人工程及用户设置。

Nano Installer 可读取匹配的 NSIS 卸载项和 install-state.ini 迁移旧安装。反向迁移时 NSIS 提示先卸载 Nano 版。Nano 构建前执行配置语法检查，构建后执行 verify。若启用 Nano 的分离签名，保留同名 .sig.json。默认构建不提供 Windows 发布者签名。

## 交付验收

先将 ZIP 解压到新的目录。macOS 用 `codesign --verify --deep --strict "$APP"` 核对整个应用。Windows 检查安装目录中的 `mcp\NanoVideo.Mcp.exe` 和 `Skills\nanovideo-mcp\SKILL.md`，服务仍被占用时升级或卸载应中止。再按[隔离启动与发布包验证](mcp.zh-CN.md#隔离启动与发布包验证)运行原生工作台与真实 MCP SDK 联测。联测配置单独存放，避免改动日常客户端或脚本授权。

1. 从解压、挂载或安装目录启动。移除开发机的媒体工具变量，切换到无关目录，再执行 `NanoVideo.Desktop --export <工程路径> <新文件.mp4>`。核对画面、音频、章节、脚本授权及取消后留下的文件。
2. 用 v1 工程试听、拖动定位、导出带转场的片段。分别记录实机设备、系统、驱动、请求模式、实际后端、首帧回退及 GPU 不可用时的行为。
3. Windows 使用隔离账户分别验证两种安装范围、同安装器升级、NSIS 迁移到 Nano、反向迁移提示、程序占用、中文与空格目录和卸载保留用户数据。平台和设备实测结果单独记录。
