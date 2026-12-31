using System.Runtime.CompilerServices;
using Avalonia.Controls;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly ConditionalWeakTable<WorkbenchTool, ScriptPreviewCheckpoint> previewCheckpoints = new();

    private Control? CreateScriptPreview(AssetTreeRow row)
    {
        var owner = buildingInspector?.Tool ?? MainInspector;
        if (!trust.IsTrusted || File is null || InspectorVersion is not { } version ||
            assets.Model.Describe(row.Id) is not { Missing: false } info)
        {
            previewCheckpoints.Remove(owner);
            return null;
        }
        var generation = trust.Generation;
        var build = version.AvailableEditors;
        var registration = build.Success ? build.PreviewFor(info) : null;
        bool HasSource(Guid source) => Document.Scripts.Any(script => script.Id == source && !script.Missing);
        if (previewCheckpoints.TryGetValue(owner, out var previous) &&
            (!previous.Matches(generation, info, registration) || !HasSource(previous.Registration.SourceId)))
        {
            previewCheckpoints.Remove(owner);
            previous = null;
        }
        var compileFallback = registration is null;
        if (registration is null)
        {
            // A broken editor-only assembly can be excluded from AvailableEditors while the runtime still compiles.
            // Never resurrect a removed registration or a previous project's trusted build.
            if (version.EditorBuild.Success || previous is null ||
                build.Success && build.Scripts.Any(script => script.Id == previous.Registration.SourceId))
            {
                previewCheckpoints.Remove(owner);
                return null;
            }
            build = previous.Build;
            registration = previous.Registration;
        }
        if (!HasSource(registration.SourceId))
        {
            previewCheckpoints.Remove(owner);
            return null;
        }
        var revision = projectRevision;
        var id = row.Id;
        var session = ProjectId;
        bool Current() => !closing && ProjectId == session && generation == trust.Generation && trust.IsTrusted &&
            projectRevision == revision && ReferenceEquals(InspectorVersion, version);

        ScriptPreviewSession Create(ProjectScripts scripts, double position) =>
            new(scripts, id, position, Document.FrameRate,
                () => InspectorAssets() ?? throw new InvalidOperationException(UiLanguage.Get("InspectorResultInvalid")),
                Current, LogSink("Inspector", id, scripts.CacheKey));

        ScriptPreviewSession? Retry(double position)
        {
            if (!Current() || !previewCheckpoints.TryGetValue(owner, out var last) ||
                last.Build.CacheKey == build.CacheKey || !HasSource(last.Registration.SourceId) ||
                assets.Model.Describe(id) is not { } active || !last.Matches(trust.Generation, active, registration))
            {
                return null;
            }
            return Create(last.Build, position);
        }

        var preview = new ScriptInspectorPreview(id, position => Create(build, position), Retry,
            compileFallback ? UiLanguage.Get("CompileFailedFallback") : null);
        preview.Accepted += () =>
        {
            if (Current() && !compileFallback && !info.MissingReference)
            {
                previewCheckpoints.AddOrUpdate(owner, new(generation, info, registration, build));
            }
        };
        preview.Failed += error => LogEditorMessage("Error", "Inspector", error.Message, id, stack: error.StackTrace);
        return preview;
    }
}
