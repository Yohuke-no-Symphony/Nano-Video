# 桌面应用打包

在仓库根目录使用 PowerShell 7.2 或更高版本和 [global.json](../global.json) 指定的 .NET 10 SDK。建议先运行 `pwsh -NoProfile -File ./scripts/build.ps1` 完成构建和测试。

[publish.ps1](../scripts/publish.ps1) 按平台发布自包含的 Release 目录和 ZIP。首次构建可能需要 NuGet 还原目标平台的运行时。目标机器无需另外安装 SDK 或 .NET。C# 节点使用独立的 `VisualMusic.Scripting` 进程，Roslyn 要从文件读取程序集，因此保留各个程序集和本机启动器，关闭裁剪、单文件发布和 AOT。

## macOS Apple 芯片

在 macOS 安装并选好 Xcode 命令行工具。下面的 zsh 命令使用本机 Homebrew 已安装的 FFmpeg。

```sh
pwsh -NoProfile -File ./scripts/publish.ps1 -Rid osx-arm64 \
  -ToolsDirectory "$(brew --prefix ffmpeg)"
```

产物为 `artifacts/releases/VisualMusic-osx-arm64/Visual Music.app` 和 `artifacts/releases/VisualMusic-osx-arm64.zip`。脚本生成 `Info.plist`，将应用、脚本进程和 `tools` 放在 `Contents/MacOS`。它检查 arm64 架构，递归收集三件套依赖的非系统动态库，把副本的链接改到 `@loader_path`。对使用 Homebrew `sdl2-compat` 的构建还会收集它动态加载的 SDL3。原安装目录保持不变。

脚本使用本机临时签名并校验应用，随后用 `ditto` 归档。可通过 Finder 或以下方式解包再验签，保留签名所用的扩展属性。

```sh
ditto -x -k artifacts/releases/VisualMusic-osx-arm64.zip artifacts/check-mac
codesign --verify --deep --strict "artifacts/check-mac/Visual Music.app"
open "artifacts/check-mac/Visual Music.app"
```

此流程用于本地验证，未使用 Developer ID 或完成公证。对外发布前需确认应用标识符、签名身份和分发要求。

## Windows x64

准备同一版本的 x64 FFmpeg 工具。以下 PowerShell 示例使用已解压的 Gyan shared 包，目录内含 `bin`、`LICENSE` 和 `README.txt`。

```powershell
pwsh -NoProfile -File ./scripts/publish.ps1 -Rid win-x64 -ToolsDirectory 'C:\Tools\ffmpeg-shared'
```

也可在 macOS 上把 `-ToolsDirectory` 指向已解压的 Windows 目录并交叉发布。脚本复制三个程序和同目录的 DLL，检查 PE 架构和导入表中列出的 FFmpeg、SDL 动态库。交叉发布时仍需在 Windows 上验证本机依赖、启动和音视频播放。

产物为 `artifacts/releases/VisualMusic-win-x64` 和同名 ZIP。完整解压后启动 `VisualMusic-win-x64\VisualMusic.Desktop.exe`。Windows 产物未签名。

## 工具与资源

- 两个平台可指定 `-OutputDirectory` 改变输出根目录。已有对应目录或 ZIP 时脚本会停止，保留此前的结果。
- `-ToolsDirectory` 接收工具根目录或其 `bin`。需提供 `ffmpeg`、`ffprobe` 和 `ffplay`，Windows 使用同名的 `.exe`。软件编码需要 `libx264`、`libx265` 和 `aac`。脚本不下载媒体工具。
- 省略该参数可构建依赖外部媒体工具的版本。按需设置 `VISUALMUSIC_FFMPEG`、`VISUALMUSIC_FFPROBE`、`VISUALMUSIC_FFPLAY` 为可执行文件的绝对路径。未设置时应用依次查找启动器目录、其下的 `tools` 和 `PATH`。Finder 启动时可能没有登录 shell 的环境变量。直接交付本机使用的包建议包含三件套。
- 脚本收集工具目录现有的许可证和说明文件。macOS 放在 `Contents/Resources/licenses`，Windows 放在 `tools`。公开分发前请按所选版本逐项核对许可证、源码提供方式和第三方依赖，脚本没有完成这些审查。
- 发布项目包含[模板与节点组](library.md)。脚本比对 `Templates/Builtin/*.vmusic` 与 `NodeGroups/Builtin/*.json` 在源码和发布目录中的文件哈希。旧版模板文件随包保留，v2 模板列表会过滤不兼容版本。节点组使用独立格式。个人工程、用户资源库和参考作品不在发布范围内。
- `Presets/Transitions/*.vmgraph` 必须包含完整的 30 份只读转场图。发布脚本检查数量、类型、标识非空且唯一，并逐份核对副本哈希。丢失文件或内容不符会中止打包。交付时保留启动器旁的资源目录，工程通过预设标识引用这些图。

## 验收

发布脚本校验两个启动器的架构及运行时配置、九个[产品模块](architecture.md)（含 `VisualMusic.Timeline.dll`）、Roslyn 引用和关键本机库。在可运行目标程序的本机上，脚本还会实际调用随包的 `VisualMusic.Scripting --script-worker` 编译并执行一段代码，核对结果为 `1.75`。随包提供媒体工具时检查三件套的版本命令和 FFmpeg 编码器列表。

最终验收使用解压后的应用，在每个目标平台分别记录结果。

1. 新建 v2 空白工程，确认「内置预设」有三类转场，旧版模板未列入可选项。导入自有图片、视频、音乐和一条分轨，排成两段画面，为切点添加交叉溶解。
2. 复制转场到工程，在可编辑图中插入节点组并应用一个自编的 C# 节点。添加章节标记，试听混音、跳转到转场中段并核对脚本结果。
3. 保存、重开，检查轨道、图引用和章节。保存个人模板并用它创建工程，导出短片，核对画面、声音和章节。确认应用及媒体工具不依赖开发机路径。
