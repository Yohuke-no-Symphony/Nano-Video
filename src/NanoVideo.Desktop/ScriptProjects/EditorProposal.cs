using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed record EditorProposal(string Icon, string Title, string Detail, VideoTime? Start = null, VideoTime Duration = default)
{
    public static IEnumerable<EditorProposal> List(ProjectDocument document, EditorChangeSet changes)
    {
        var names = document.Sequence.Tracks.ToDictionary(track => track.Id, track => track.Name);
        var clips = document.Sequence.Tracks.SelectMany(track => track.Clips).ToDictionary(clip => clip.Id);
        foreach (var track in changes.AddTracks)
        {
            names[track.Id] = track.Name;
            yield return new("Plus", track.Name, UiLanguage.Get("EditorToolTrack"));
        }
        foreach (var (track, clip) in changes.AddClips)
        {
            clips[clip.Id] = clip;
            var detail = UiLanguage.Format("EditorToolClip", names[track], clip.Start, clip.End);
            var count = clip.Curves.Sum(curve => curve.Keys.Length);
            if (count > 0)
            {
                detail += " · " + UiLanguage.Format("EditorToolKeys", count);
            }
            yield return new(clip.Text is not null ? "TextLayer" : "Plus", clip.Name, detail, clip.Start, clip.Duration);
        }
        foreach (var (id, text) in changes.TextChanges)
        {
            var clip = clips[id];
            yield return new("Edit", clip.Name, $"{clip.Text?.Content}  →  {text}", clip.Start, clip.Duration);
        }
        var variables = document.Sequence.Blackboard.Variables.ToDictionary(variable => variable.Id);
        foreach (var edit in changes.BlackboardEdits)
        {
            var clip = clips.GetValueOrDefault(edit.ClipId ?? edit.Address?.Target.ObjectId ?? Guid.Empty);
            var input = edit.ClipId.HasValue ? document.Timelines.FirstOrDefault(t => t.Id == clip?.CompositionId)?
                .Sequence.Blackboard.Variables.FirstOrDefault(variable => variable.Id == edit.VariableId) : null;
            var variable = edit.Variable ?? input ?? variables.GetValueOrDefault(edit.VariableId);
            var title = variable?.Name ?? edit.VariableId.ToString("N");
            if (edit.Variable is not null)
            {
                variables[edit.VariableId] = edit.Variable;
            }
            var value = edit.Variable?.DefaultValue ?? edit.Value;
            var details = edit.Address is { } address ? (clip?.Name ?? names.GetValueOrDefault(address.Target.ObjectId) ??
                address.Target.ObjectId.ToString("N")) + " · " + address.Target.Property :
                value?.Text ?? value?.Value?.ToString() ?? value?.AssetId?.ToString("N");
            if (edit.ClipId.HasValue)
            {
                title = clip?.Name + " · " + title;
            }
            var operation = UiLanguage.Get("EditorBlackboard" + edit.Operation);
            yield return new("Edit", title, details is null ? operation : operation + " · " + details,
                clip?.Start, clip?.Duration ?? 0);
        }
        foreach (var (target, driver) in changes.Bindings)
        {
            var clip = clips.GetValueOrDefault(target.ObjectId);
            var title = clip?.Name ?? names.GetValueOrDefault(target.ObjectId) ?? target.ObjectId.ToString("N");
            yield return new("Link", $"{title} · {target.Property}",
                UiLanguage.Format("EditorToolBinding", UiLanguage.Get("Driver" + driver.Operation)),
                clip?.Start, clip?.Duration ?? 0);
        }
    }
}
