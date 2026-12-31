using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Editors;

internal sealed record EditorWindowUpdate(ProjectScripts Build, ProjectResource[] Resources, EditorSnapshot Snapshot,
    EditorSelection Selection, Task<AssetReader>? Reader, Action<ScriptLog> Log, Func<bool> IsCurrent);
