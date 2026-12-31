using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<string, RigEditorSession> rigSessions = [];

    private static string RigGroup(ProjectResource resource, string key) =>
        RigResources.IsAnimation(resource) ? key : resource.Extension;

    private void OpenRigPanel(ProjectResource resource, string key, Func<Control> create, Action close)
    {
        var group = RigGroup(resource, key);
        var bench = Window.Workbench;
        bench.OpenEditor(key, RigEditorTitle(resource), () =>
        {
            if (!rigSessions.TryGetValue(key, out var session))
            {
                session = new(group, create(), close);
                rigSessions.Add(key, session);
            }
            return session.View;
        }, () => CanCloseRigPanel(key, group), () =>
        {
            foreach (var (id, session) in rigSessions.Where(pair => pair.Value.Group == group).ToArray())
            {
                rigSessions.Remove(id);
                session.Close();
            }
        }, group);
        historyEditor = bench.Editors[key];
        UpdateHistoryLabels();
    }

    private bool CanCloseRigPanel(string key, string group)
    {
        var pending = rigSessions.Values.Where(session => session.Group == group && session.Pending is not null)
            .ToDictionary(session => session, session => session.Pending);
        if (pending.Count == 0)
        {
            return true;
        }
        if (rigClosePrompt)
        {
            return false;
        }
        rigClosePrompt = true;
        var active = rigSessions[key];
        Dispatcher.UIThread.Post(() => _ = RunAsync(async () =>
        {
            try
            {
                // A later cancellation must leave even the drafts marked for discard intact.
                foreach (var session in pending.Keys.OrderByDescending(item => item == active))
                {
                    if (rigSessions.GetValueOrDefault(key) != active ||
                        !ReferenceEquals(session.Pending, pending[session]))
                    {
                        return;
                    }
                    var accepted = session.View.DataContext switch
                    {
                        RigEditorViewModel rig => await ResolveRigAsync(rig, Window),
                        RigAnimatorViewModel motion => await ResolveMotionAsync(motion, Window),
                        _ => false
                    };
                    if (!accepted)
                    {
                        return;
                    }
                }
                if (rigSessions.GetValueOrDefault(key) == active &&
                    !rigSessions.Values.Any(session => session.Group == group && session.Pending is { } draft &&
                        !ReferenceEquals(draft, pending.GetValueOrDefault(session))))
                {
                    Window.Workbench.CloseEditor(key, force: true);
                }
            }
            finally
            {
                rigClosePrompt = false;
            }
        }));
        return false;
    }

    private void RestoreRigPanels()
    {
        if (workspace.Layout is not { } layout)
        {
            return;
        }
        var resources = Document.Resources.Where(r => !r.Missing && (r.Extension == ".nvrig" || RigResources.IsMotion(r)))
            .ToDictionary(r => r.Extension == ".nvrig" ? RigKey(r.Id) : MotionKey(r.Id));
        var tabs = Tabs(layout.Main).Concat(layout.Floating.SelectMany(item => Tabs(item.Content)));
        HashSet<string> restored = [];
        foreach (var tab in tabs.OrderByDescending(item => item.Active))
        {
            if (!resources.TryGetValue(tab.Id, out var resource))
            {
                continue;
            }
            if (!restored.Add(RigGroup(resource, tab.Id)))
            {
                // Older layouts could have multiple windows of the same kind.
                if (workspace.States.TryGetValue(tab.Id, out var state))
                {
                    workspace.Remember("closed:" + tab.Id, state);
                }
                continue;
            }
            _ = RunAsync(() => ResourceCommandAsync(resource.Extension == ".nvrig" ? "Open" : "EditMotion", resource.Id));
        }
        if (rigSessions.Count > 0)
        {
            Window.Workbench.RestoreEditors();
        }

        static IEnumerable<EditorTab> Tabs(LayoutNode node) => node.Editors.Concat(node.Children.SelectMany(Tabs));
    }
}
