# Third-party code and components in NanoVideo

English · [简体中文](THIRD-PARTY-NOTICES.zh-CN.md)

## Bundled fonts

[Noto Sans SC 2.004](fonts/NotoSansSC/OFL.txt) and [Noto Serif SC 2.003](fonts/NotoSerifSC/OFL.txt) are unmodified variable fonts distributed under the SIL Open Font License 1.1. The application includes each font with its copyright and license text in `Fonts/`. Keep the corresponding license with any fonts you redistribute.

## Intel oneVPL

Windows builds link the [Intel oneVPL dispatcher 2.17.0](https://github.com/intel/libvpl/releases/tag/v2.17.0) for Quick Sync hardware sessions. Copyright (c) 2020 Intel Corporation, MIT license. See `licenses/onevpl/` for the license and third-party notices.

## AegiNext

NanoVideo's native media, dependency setup and installers draw on or adapt [AegiNext](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/tree/dc09609d4965f10d496a780c859d26b3b7b3d2c0) at commit `dc09609d4965f10d496a780c859d26b3b7b3d2c0`. The original work by AegiNext contributors is distributed under the [GNU GPL v3](LICENSE).

- Native media code derives from native/shared, native/decoder, native/audio and native/export. NanoVideo has its own C interface, timeline frame retrieval and full-frame encoding paths.
- Native SDK manifests and scripts derive from native/sdk-dependencies.json, src/AegiNext.Media/Probing/ffmpeg-toolchain.json and scripts/build. NanoVideo retains the FFmpeg toolchain, cache verification and installer detection, and uses this repository's CMake entry point and runtime checks.
- Windows installers adapt WindowsInstaller, NsisInstaller and the .nsiw templates under scripts/publish. Changes cover product identification, programs, icons, update detection and uninstall scope. NanoVideo leaves user data intact.

The local MCP integration also adapts [AegiNext commit 01b3036395951fcc8dbc6d0ef2e2491ec388350c](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/tree/01b3036395951fcc8dbc6d0ef2e2491ec388350c), originally written by AegiNext contributors under the [GNU GPL v3](LICENSE). NanoVideo made the following changes in December 2026.

- Pipes, service settings and client credentials derive from `AegiNext/src/AegiNext.Mcp.Protocol/` and `AegiNext/src/AegiNext.Mcp/`. Additions include window and project session routing, tool capability discovery, revision checks and request receipts.
- The desktop connection adapts `AegiNext/src/AegiNext.Desktop/Automation/McpDesktopAutomation.cs`. Client configuration, installation detection and Skill installation adapt `AegiNext/src/AegiNext.Desktop/Settings/Mcp/McpHarness*.cs`. Related tests adapt `AegiNext/Tests/AegiNext.Desktop.Tests/Settings/McpHarness*Tests.cs`. NanoVideo has its own configuration directory, credentials, service name and English Skill.

## Bundled script SDK

The private [Microsoft .NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) includes its original `LICENSE.txt` and `ThirdPartyNotices.txt` in `dotnet/` under macOS bundle resources or the Windows installation directory. See [the SDK lock](scripts/build/compiler-sdk.json) for versions and archive checksums.

## Runtime dependencies

- [Model Context Protocol C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) 2.4.0, © Model Context Protocol a Series of LF Projects, LLC., Apache-2.0.
- [Tomlyn](https://github.com/xoofx/Tomlyn) 0.19.0, Alexandre Mutel, BSD-2-Clause.
- [YamlDotNet](https://github.com/aaubry/YamlDotNet) 18.1.2, Copyright (c) Antoine Aubry and contributors, MIT.

The distribution's `licenses` directory contains licenses for FFmpeg and its bundled libraries, plus NuGet package notices and licenses. See sdk-dependencies.json for SDK sources, build arguments and checksums. Look under NanoVideo.app/Contents/Resources on macOS and the application directory on Windows. The bundled .NET runtime retains its original license and third-party notices.

Use the license and source records to verify distribution contents. Before redistributing, check the corresponding build's sources, modification records and platform runtime redistribution requirements.

## HLSL compilation and rendering

- [DirectX Shader Compiler](https://github.com/microsoft/DirectXShaderCompiler) uses the DXC dynamic library bundled with MonoGame.Tool.Dxc. Interface headers come from DirectXShaderCompiler v1.8.2505.1. See `licenses/nuget/MonoGame.Tool.Dxc` in the distribution for the corresponding open-source licenses and third-party notices.
- [Vulkan-Headers](https://github.com/KhronosGroup/Vulkan-Headers) v1.4.363, Copyright 2015–2026 The Khronos Group Inc., Apache-2.0.
- [SPIRV-Reflect](https://github.com/KhronosGroup/SPIRV-Reflect) vulkan-sdk-1.4.328.1, Copyright 2017–2022 Google Inc., Apache-2.0.
- [SPIRV-Headers](https://github.com/KhronosGroup/SPIRV-Headers) vulkan-sdk-1.4.328.1, Copyright 2014–2024 The Khronos Group Inc., MIT.
- [MoltenVK](https://github.com/KhronosGroup/MoltenVK) and [SwiftShader](https://swiftshader.googlesource.com/SwiftShader/) use the dynamic libraries provided by Silk.NET.MoltenVK.Native and Silk.NET.Vulkan.SwiftShader.Native respectively, Apache-2.0.

The complete Apache-2.0 and MIT licenses above ship in `licenses/nuget`. Find package versions in `packages.json` there. Developers may opt to use an external glslc. The application ships without that tool.
