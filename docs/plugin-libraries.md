# Project plugin libraries

English · [简体中文](plugin-libraries.zh-CN.md)

## Add a library

Put a managed .NET DLL, native Windows DLL, macOS dylib or Linux so file under `Assets/`. You can also drop the file into the Project panel. Select the file to see its binary format, path, target system and CPU. Managed assemblies also show their name and version. Detection reads headers and metadata without running code.

Choose the allowed operating system and CPU in the Inspector. **Apply** saves the selection in the file's `.meta` sidecar. **Revert** restores the saved selection. Move or distribute both files together. Project Settings lists project libraries and links back to their Inspectors.

- **Any** preserves the restrictions in the binary itself. For example, a universal macOS binary with Arm64 and X64 slices works with either architecture on macOS. The CPU is the architecture of the running process.
- Keep variants in separate directories, for example `Assets/Codec/macOS/libcodec.dylib` and `Assets/Codec/Linux/libcodec.so`. Folder names do not select the platform. NanoVideo filters variants before checking for duplicate file names and managed assembly identities. If two copies still match, narrow their constraints.
- Put dependencies that only editor tools need under `Assets/Editor/`. Runtime assemblies cannot reference those libraries. Export snapshots keep the matching runtime dependencies. Asset packages exported with script dependencies preserve additional platform variants and native files because a script can compute a library name at runtime.

## Use a managed DLL

Compatible DLLs have **Auto reference** enabled by default. To opt a library out of automatic references, clear it on that DLL. In an assembly definition, enable **Override precompiled references** and select the complete list for that assembly. An empty override selects no managed libraries.

```json
{
  "name": "Show.Effects",
  "overrideReferences": true,
  "precompiledReferences": ["Palette.dll"]
}
```

An older definition that lists precompiled references and omits `overrideReferences` keeps that explicit list. A missing or incompatible explicit dependency produces a build diagnostic. The generated IDE projects follow the same selection. Add all required managed dependencies under `Assets/` and enable them for the consuming assembly. See [assembly definitions](script-projects.md#assembly-definitions-and-references).

Expand a managed DLL in Project to browse recognized public types, including settings, nodes, components and editor tools. **Show all public types** reveals other exported types. These rows are read-only metadata. Double-click a registered settings class to open its page.

## Call a native library

For a library exporting the C function `int GetLevel(void)`, place `codec.dll`, `libcodec.dylib` or `libcodec.so` in the project and call it from project C#.

```csharp
using System.Runtime.InteropServices;

public static class Codec
{
    [DllImport("codec", CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetLevel();
}
```

Use the logical name or exact filename. Native code loads on demand. A worker uses the bytes captured for its script revision, so replacing a file cannot change an in-flight render. After a refresh, subsequent builds use the replacement. If the desktop process still holds a native library, follow the restart notice. Check ABI, exported symbol names and native dependencies if a call fails.

## Write a project editor tool

Create `Assets/Editor/LevelTool.cs`. For a named assembly, enable **Avalonia controls** in its `.asmdef` Inspector (`"enableAvalonia": true`). The assembly is then editor-only.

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

Release event handlers and owned resources in `Dispose`. You may also compile the tool against the same host contracts and Avalonia version and put its DLL under `Assets/Editor/`. Avoid shipping copies of host assemblies. Review the entire project before granting trust. Tools in a trusted project run in the desktop process, and later changes to that project can run automatically.

## Verify a source build

Run the native probe from the repository root with an empty output directory. It creates a temporary project, compiles a managed DLL, checks the recognized and public type lists, captures the Inspector and closes the window. Use `--headless-plugin` for the headless equivalent.

```sh
dotnet build tests/NanoVideo.Desktop.Ui.Tests -c Release -p:NanoVideoNativeCheck=true
dotnet tests/NanoVideo.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll artifacts/plugin-check --native-plugin
```
