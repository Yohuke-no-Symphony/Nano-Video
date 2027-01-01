# 工程插件库

[English](plugin-libraries.md) · 简体中文

## 添加库

把托管 .NET DLL、Windows 原生 DLL、macOS dylib 或 Linux so 放入 `Assets/`，也可以直接拖入工程面板。选中文件后，检查器会显示二进制格式、文件路径、目标系统和 CPU。托管程序集还会显示程序集名和版本。识别过程只读取文件头和元数据，不执行代码。

在检查器中选择允许使用的操作系统和 CPU。点击「应用」把设置保存到同名 `.meta` 文件，点击「还原」恢复已保存的选择。移动或分发库时请保留对应的 `.meta`。工程设置提供插件清单，可从清单定位到对应检查器。

- 选「不限」时仍需满足二进制文件自身的要求。例如，包含 Arm64 和 X64 两种架构的 macOS 通用库可在这两种 macOS 进程中使用。CPU 按当前进程的架构判断。
- 同一个库的不同版本可分别放在 `Assets/Codec/macOS/libcodec.dylib` 和 `Assets/Codec/Linux/libcodec.so` 等目录。目录名不决定兼容平台。NanoVideo 先筛选平台，再检查文件重名和托管程序集标识冲突。如果两个版本仍同时匹配，请收窄各自的平台范围。
- 仅供编辑工具使用的库放在 `Assets/Editor/`。渲染程序集无法引用该目录中的库。导出快照只保留当前平台需要的运行时依赖。随脚本依赖一起导出的资产包会保留其他平台版本和原生库，因为脚本可能动态决定调用哪个库。

## 使用托管 DLL

兼容的托管 DLL 默认开启「自动引用」。可在 DLL 检查器中关闭该选项。为某个程序集指定依赖时，在程序集定义中勾选「覆盖预编译引用」，选中此程序集需要的全部库。勾选后留空表示不引用任何托管库。

```json
{
  "name": "Show.Effects",
  "overrideReferences": true,
  "precompiledReferences": ["Palette.dll"]
}
```

旧的程序集定义如果已有非空的预编译引用列表且省略了 `overrideReferences`，仍按该列表加载。显式引用的库缺失或与当前平台不兼容时，编译会报告错误。生成的 IDE 工程采用同一套筛选规则。请将依赖的其他托管库一并放在 `Assets/`，并为调用方程序集启用它们。详见[程序集定义](script-projects.zh-CN.md)。

在工程面板中展开托管 DLL，可浏览 NanoVideo 能识别的公开类型，例如设置、节点、组件和编辑器工具。勾选「显示全部公开类型」可查看其他导出类型。类型子项是只读元数据，双击已注册的设置类可跳转到对应页面。

## 调用原生库

假设原生库导出了 C 函数 `int GetLevel(void)`，将 `codec.dll`、`libcodec.dylib` 或 `libcodec.so` 放入工程后，可以在工程 C# 中这样调用。

```csharp
using System.Runtime.InteropServices;

public static class Codec
{
    [DllImport("codec", CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetLevel();
}
```

可使用逻辑名称或完整文件名。原生代码按需加载。脚本工作进程使用随当前脚本版本冻结的库文件内容，正在进行的渲染不会因替换库而改变。刷新后，新构建会使用替换后的版本。如果桌面主进程仍持有原生库，请按提示重启。调用失败时，请检查 ABI、导出符号名和其他原生依赖。

## 编写工程编辑器工具

创建 `Assets/Editor/LevelTool.cs`。如果使用命名程序集，请在对应 `.asmdef` 检查器中勾选「启用 Avalonia 控件」（`"enableAvalonia": true`）。该程序集会自动设为仅编辑器使用。

```csharp
using Avalonia.Controls;
using NanoVideo.Desktop.Extensions;

public sealed class LevelTool : IDesktopExtension
{
    public void Register(DesktopExtensionRegistry registry)
    {
        registry.RegisterWindow("demo.level", "Tools/Level", _ =>
            new TextBlock { Text = "Level" });
    }

    public void Dispose()
    {
    }
}
```

在 `Dispose` 中移除事件订阅并释放工具持有的资源。也可以使用宿主提供的接口程序集和相同版本的 Avalonia 编译工具，将 DLL 放入 `Assets/Editor/`。分发时请避免重复附带宿主程序集。授权前请审查整个工程，受信任工程的工具会在桌面主进程中运行，后续改动也会自动生效。

## 验证源码构建

在仓库根目录运行原生探针，指定一个空目录保存截图。探针会创建临时工程、编译托管 DLL、检查默认和全部公开类型列表、截取检查器并关闭窗口。无窗口环境可改用 `--headless-plugin`。

```sh
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoNativeCheck=true
dotnet tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll artifacts/plugin-check --native-plugin
```
