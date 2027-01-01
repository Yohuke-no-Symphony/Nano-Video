# Settings pages and project defaults

English · [简体中文](settings.zh-CN.md)

Open Preferences or Project Settings from Edit. Press Ctrl+F or ⌘F to search, select a result with the arrow keys and press Enter to jump to it. Changing pages keeps your draft. Applying project settings creates one undoable edit. Save the project to share it.

| Location | Scope |
| --- | --- |
| Preferences → Appearance and colors | Use dark, light or the system theme. Edit each palette separately. The active palette previews across local windows. The other palette has an inline preview. Reset one group at a time. Apply saves the result. Cancel or close to undo the preview. |
| Preferences → Workbench | Project panel columns, thumbnail size, snapping and normal, ripple or overwrite editing. |
| Preferences → External tools | Script editor, IDE files and applications for images, audio and video. |
| Project Settings → General | Project name and default namespace for new C# scripts. |
| Project Settings → Import defaults | New images, videos and audio files inherit these values. Existing assets keep their own import settings. |
| Project Settings → Timeline → New clips | Stills default to five seconds. Transitions default to one second and respect the shorter adjacent clip. Existing clips keep their durations. |
| Project Settings → Scripts and plug-ins | Find assemblies and libraries in the Project panel. Configure compatibility, automatic references and type visibility in the file Inspector. |

The project format remains v1. Older projects use built-in defaults for missing fields. Themes, IDE paths and local plug-in preferences stay on this device.

## Add a project settings page

Save the following class as `Assets/SubtitleSettings.cs` or put a managed DLL containing it under `Assets/`. Only authorize trusted projects. Authorization covers future changes and editor code running in the desktop process. Safe mode allows metadata browsing and disables plug-in pages.

```csharp
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace Show;

[ProjectSettings("Subtitles/Layout/Line breaks", Id = "show.subtitles.layout",
    Keywords = new[] { "wrap", "captions" })]
public sealed class SubtitleSettings
{
    [Input("limit", "Characters per line", 20)]
    public int Limit { get; set; } = 20;

    [Input("style", "Text style")]
    public AssetRef<TextStyleAsset> Style { get; set; }
}
```

After compilation, open Project Settings → Subtitles → Layout → Line breaks. Enter 16, choose a text style and click Apply. The path sets the location in the tree. `Id` and the first argument of each `Input` set the storage keys. The default page ID is the fully qualified type name. Choose a stable unique ID to preserve values when moving or renaming a page. Use a public class with a public parameterless constructor and initialize properties to their defaults. The generated form reads public writable `[Input]` properties. Saved data survives missing plug-ins.

- Call `snapshot.GetSettings<Show.SubtitleSettings>()` from editor tools and `frame.GetSettings<Show.SubtitleSettings>()` from render scripts. Import `NanoVideo.Scripting` in both. Each call returns a copy of the current snapshot. Load the style using `settings.Style.Load(frame.AssetDatabase)`.
- Copy the limit into a new clip to preserve that value. Read it every frame to follow the next preview update. An export already in progress keeps its settings and referenced assets.
- Use `[Preferences("Subtitles/Tools", Id = "show.local")]` for local pages. Read them with `DesktopEditorContext.GetPreferences<T>()`. Keep project-specific asset IDs out of local preferences.

## Customize one field or the entire page

Save this class as `Assets/Editor/LineLimitEditor.cs`. It replaces the character limit field and keeps the standard style picker. Omit the field key in the attribute to replace the entire form. The control receives the draft as its `DataContext` after construction. Access it from bindings or events. Edit the draft directly and let the window handle Apply and Cancel.

```csharp
using Avalonia.Controls;
using NanoVideo.Desktop.Extensions;

namespace Show;

[SettingsEditor(typeof(SubtitleSettings), "limit")]
public sealed class LineLimitEditor : Button
{
    public LineLimitEditor()
    {
        Content = "Use 16 characters";
        Click += (_, _) => ((SubtitleSettings)DataContext!).Limit = 16;
    }
}
```

For an explicit `.asmdef`, enable Avalonia on the control assembly and reference the assembly containing the settings class. Keep settings needed for rendering in a regular runtime assembly. See [editor windows](editor-windows.md) for AXAML and compiled bindings, and [project plug-in libraries](plugin-libraries.md) for binary dependencies and native libraries.

## External tools

Leave arguments blank for automatic IDE integration. Custom templates support `{project}`, `{directory}`, `{file}`, `{line}` and `{column}` for the solution, directory, source, line and column. Double quotes group text containing spaces. NanoVideo splits arguments before substituting paths and passes them directly to the process. The system default uses file associations. Additional extensions can be entered as `.json, .csv`. IDE visibility options affect auxiliary files. Required sources, AXAML and references stay synchronized. Regeneration prompts for backup. See [script projects](script-projects.md).

Choose separate applications for images, audio and video or leave a field empty for the system default. Right-click an editable source in the Project panel and choose Open in external editor. Double-click still previews the asset. Refresh manually after saving if automatic refresh is off.
