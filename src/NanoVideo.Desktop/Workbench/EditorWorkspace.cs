namespace NanoVideo.Desktop.Workbench;

// Keep project-bound window identities and opted-in view preferences outside the project and global layout slots.
internal sealed record EditorWorkspace(WorkbenchLayout? Layout, Dictionary<string, string> States)
{
    internal static EditorWorkspace Read(string path)
    {
        var saved = WorkbenchLayoutStore.Read<EditorWorkspace>(path);
        if (saved is null)
        {
            return new(null, []);
        }
        if (saved.Layout?.IsValid() == false || saved.States is null)
        {
            throw new InvalidDataException(UiLanguage.Get("DamagedLayout"));
        }
        return saved;
    }

    internal string? Recall(string instance, string? fallback)
    {
        if (States.TryGetValue(instance, out var value))
        {
            return value;
        }
        return fallback is null ? null : States.GetValueOrDefault(fallback);
    }

    internal void Remember(string key, string? value)
    {
        if (value is null)
        {
            States.Remove(key);
        }
        else
        {
            States[key] = value;
        }
    }

    // Missing or disabled extensions must not erase the rest of a workspace. Keep their tabs in the file only.
    internal WorkbenchLayout PreserveMissing(WorkbenchLayout current, HashSet<string> waiting)
    {
        if (Layout is null || waiting.Count == 0)
        {
            return current;
        }

        var present = current.EditorIds.ToHashSet();
        var main = current.Main;
        var windows = current.Floating.ToList();
        Restore(Layout.Main, null);
        foreach (var window in Layout.Floating)
        {
            Restore(window.Content, window);
        }
        return new(main, [.. windows]);

        void Restore(LayoutNode old, DetachedLayout? detached)
        {
            foreach (var child in old.Children)
            {
                Restore(child, detached);
            }
            foreach (var tab in old.Editors.Where(tab => waiting.Contains(tab.Id) && !present.Contains(tab.Id))
                         .OrderBy(tab => tab.Index))
            {
                var placed = false;
                LayoutNode Insert(LayoutNode node, bool fallback = false)
                {
                    if (placed)
                    {
                        return node;
                    }
                    if (node.Children.Length > 0)
                    {
                        return node with { Children = node.Children.Select(child => Insert(child, fallback)).ToArray() };
                    }
                    if (!fallback && !node.Tabs.Intersect(old.Tabs).Any() && !node.EditorIds.Intersect(old.EditorIds).Any())
                    {
                        return node;
                    }

                    placed = true;
                    var index = Math.Min(tab.Index, node.Tabs.Length + node.Editors.Length);
                    var remaining = node.Editors.Select(item => item with
                    {
                        Index = item.Index < index ? item.Index : item.Index + 1, Active = item.Active && !tab.Active
                    });
                    return node with
                    {
                        Editors = [.. remaining, tab with { Index = index }],
                        Selected = tab.Active ? null : node.Selected
                    };
                }

                main = Insert(main);
                for (var i = 0; !placed && i < windows.Count; i++)
                {
                    windows[i] = windows[i] with { Content = Insert(windows[i].Content) };
                }
                if (!placed && detached is not null)
                {
                    windows.Add(detached with { Content = Insert(new(), true) });
                }
                else if (!placed)
                {
                    main = Insert(main, true);
                }
            }
        }
    }
}
