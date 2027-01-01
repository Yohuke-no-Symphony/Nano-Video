# NanoVideo 第三方代码与组件

[English](THIRD-PARTY-NOTICES.md) · 简体中文

## 随附字体

[Noto Sans SC 2.004](fonts/NotoSansSC/OFL.txt) 和 [Noto Serif SC 2.003](fonts/NotoSerifSC/OFL.txt) 是未经修改的可变字体，按 SIL Open Font License 1.1 分发。字体文件和各自的版权及许可文本位于应用的 `Fonts/` 目录。向他人分发字体时请一并保留对应的许可文本。

## Intel oneVPL

Windows 版本链接 [Intel oneVPL dispatcher 2.17.0](https://github.com/intel/libvpl/releases/tag/v2.17.0) 来建立 Quick Sync 硬件会话。Copyright (c) 2020 Intel Corporation，采用 MIT 许可。许可与第三方声明见 `licenses/onevpl/`。

## AegiNext

NanoVideo 的原生媒体、依赖准备和安装器参考或改编自 [AegiNext](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/tree/dc09609d4965f10d496a780c859d26b3b7b3d2c0)，基准提交为 `dc09609d4965f10d496a780c859d26b3b7b3d2c0`。原作由 AegiNext 项目贡献者编写，随附 [GNU GPL v3](LICENSE)。

- 原生媒体代码源于 native/shared、native/decoder、native/audio 和 native/export。NanoVideo 使用独立的 C 接口、时间线取帧和整帧编码路径。
- 原生 SDK 清单与脚本源于 native/sdk-dependencies.json、src/AegiNext.Media/Probing/ffmpeg-toolchain.json 和 scripts/build。NanoVideo 保留 FFmpeg 工具链、缓存校验和安装器探测，使用本仓的 CMake 入口与运行时验证。
- Windows 安装器改编自 scripts/publish 下的 WindowsInstaller、NsisInstaller 和 .nsiw 模板。调整了产品标识、程序、图标、更新检测和卸载范围。NanoVideo 不清理用户数据。

本机 MCP 集成另改编自 [AegiNext 提交 01b3036395951fcc8dbc6d0ef2e2491ec388350c](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/tree/01b3036395951fcc8dbc6d0ef2e2491ec388350c)，原作由 AegiNext 项目贡献者编写，沿用 [GNU GPL v3](LICENSE)。NanoVideo 于 2026 年 12 月修改了下列部分。

- 管道、服务设置和客户端凭据源于 `AegiNext/src/AegiNext.Mcp.Protocol/` 与 `AegiNext/src/AegiNext.Mcp/`。新增按窗口和工程会话路由、工具能力发现、修订检查和请求回执。
- 桌面连接适配自 `AegiNext/src/AegiNext.Desktop/Automation/McpDesktopAutomation.cs`。客户端配置、安装检测和 Skill 安装适配自 `AegiNext/src/AegiNext.Desktop/Settings/Mcp/McpHarness*.cs`。相关配置与安装测试改编自 `AegiNext/Tests/AegiNext.Desktop.Tests/Settings/McpHarness*Tests.cs`。NanoVideo 使用单独的配置目录、凭据、服务名称及英文 Skill。

## 随附的脚本 SDK

随包 [Microsoft .NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 的原始 `LICENSE.txt` 和 `ThirdPartyNotices.txt` 位于 macOS 应用资源或 Windows 安装目录下的 `dotnet/`。版本和压缩包校验值见 [SDK 锁定清单](scripts/build/compiler-sdk.json)。

## 运行时依赖

- [Model Context Protocol C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) 2.4.0，© Model Context Protocol a Series of LF Projects, LLC.，Apache-2.0。
- [Tomlyn](https://github.com/xoofx/Tomlyn) 0.19.0，Alexandre Mutel，BSD-2-Clause。
- [YamlDotNet](https://github.com/aaubry/YamlDotNet) 18.1.2，Copyright (c) Antoine Aubry and contributors，MIT。

发布目录的 licenses 子目录汇总 FFmpeg 与随附库的许可、NuGet 包的声明及附带许可。SDK 来源、构建参数和校验摘要见 sdk-dependencies.json。macOS 的许可目录位于 NanoVideo.app/Contents/Resources。Windows 的许可目录位于应用目录。随包的 .NET 运行时保留其原始许可与第三方声明。

软件包的许可与来源记录用于核对发布内容。对外分发时应同时检查相应构建版本的源代码、修改记录和平台运行时的再分发要求。

## HLSL 编译与渲染

- [DirectX Shader Compiler](https://github.com/microsoft/DirectXShaderCompiler) 使用 MonoGame.Tool.Dxc 随附的 DXC 动态库。接口头文件来自 DirectXShaderCompiler v1.8.2505.1。发布目录中的 `licenses/nuget/MonoGame.Tool.Dxc` 包含对应版本的开源许可和第三方声明。
- [Vulkan-Headers](https://github.com/KhronosGroup/Vulkan-Headers) v1.4.363，Copyright 2015–2026 The Khronos Group Inc.，Apache-2.0。
- [SPIRV-Reflect](https://github.com/KhronosGroup/SPIRV-Reflect) vulkan-sdk-1.4.328.1，Copyright 2017–2022 Google Inc.，Apache-2.0。
- [SPIRV-Headers](https://github.com/KhronosGroup/SPIRV-Headers) vulkan-sdk-1.4.328.1，Copyright 2014–2024 The Khronos Group Inc.，MIT。
- [MoltenVK](https://github.com/KhronosGroup/MoltenVK) 和 [SwiftShader](https://swiftshader.googlesource.com/SwiftShader/) 分别使用 Silk.NET.MoltenVK.Native 和 Silk.NET.Vulkan.SwiftShader.Native 提供的动态库，Apache-2.0。

上述 Apache-2.0 和 MIT 许可全文随包置于 `licenses/nuget`，包版本见该目录的 `packages.json`。开发时可选用外部 glslc，应用未随附此工具。
