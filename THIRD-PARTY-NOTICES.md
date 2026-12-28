# NanoVideo 第三方代码与组件

## AegiNext

NanoVideo 的原生媒体、依赖准备和安装器参考或改编自 [AegiNext](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/tree/dc09609d4965f10d496a780c859d26b3b7b3d2c0)，基准提交为 `dc09609d4965f10d496a780c859d26b3b7b3d2c0`。原作由 AegiNext 项目贡献者编写，随附 [GNU GPL v3](LICENSE)。

- 原生媒体代码源于 native/shared、native/decoder、native/audio 和 native/export。NanoVideo 使用独立的 C 接口、时间线取帧和整帧编码路径。
- 原生 SDK 清单与脚本源于 native/sdk-dependencies.json、src/AegiNext.Media/Probing/ffmpeg-toolchain.json 和 scripts/build。NanoVideo 保留 FFmpeg 工具链、缓存校验和安装器探测，使用本仓的 CMake 入口与运行时验证。
- Windows 安装器改编自 scripts/publish 下的 WindowsInstaller、NsisInstaller 和 .nsiw 模板。调整了产品标识、程序、图标、更新检测和卸载范围。NanoVideo 不清理用户数据。

## 运行时依赖

发布目录的 licenses 子目录汇总 FFmpeg 与随附库的许可、NuGet 包的声明及附带许可。SDK 来源、构建参数和校验摘要见 sdk-dependencies.json。macOS 的许可目录位于 NanoVideo.app/Contents/Resources。Windows 的许可目录位于应用目录。随包的 .NET 运行时保留其原始许可与第三方声明。

软件包的许可与来源记录用于核对发布内容。对外分发时应同时检查相应构建版本的源代码、修改记录和平台运行时的再分发要求。
