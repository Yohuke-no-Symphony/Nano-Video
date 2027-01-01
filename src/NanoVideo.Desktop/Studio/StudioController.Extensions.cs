using Avalonia.Controls;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Extensions;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<string, (DesktopExtensionRegistry Registry, DesktopEditorContext Context)> nativeWindows = [];

    private void InitializeExtensions()
    {
        Window.Closed += (_, _) => ClearProjectExtensions();
        Changed += RefreshProjectExtensions;
        Opened += () =>
        {
            ClearProjectExtensions();
            foreach (var key in nativeWindows.Keys.ToArray())
            {
                Window.Workbench.CloseEditor(key, force: true);
            }
            if (workspace.Layout is { } saved && Window.Workbench.Editors.Count == 0)
            {
                Window.Workbench.Apply(saved);
            }
            RestoreNativeWindows();
        };
        Changed += NotifyNativeWindows;
        host.SettingsChanged += NotifyNativeWindows;
        Window.Closed += (_, _) => host.SettingsChanged -= NotifyNativeWindows;
        SequenceEditor.SelectionChanged += NotifyNativeWindows;
        RefreshEditorMenu();
    }

    private void NotifyNativeWindows()
    {
        foreach (var (_, context) in nativeWindows.Values.ToArray())
        {
            _ = RunAsync(() =>
            {
                context.Notify();
                return Task.CompletedTask;
            });
        }
    }

    private void ExtensionsChanged()
    {
        foreach (var (key, item) in nativeWindows.ToArray())
        {
            if (!extensions.Active.Contains(item.Registry))
            {
                waitingEditors.Add(key);
                workspace.Remember(key, item.Context.LocalState);
                Window.Workbench.CloseEditor(key, force: true);
            }
        }
        RefreshEditorMenu();
        if (File is not null)
        {
            RestoreNativeWindows();
            InspectSelection();
            RefreshPinnedInspectors();
        }
    }

    private void RestoreNativeWindows()
    {
        var restored = false;
        foreach (var key in waitingEditors.Where(id => id.StartsWith("native:", StringComparison.Ordinal)).ToArray())
        {
            var parts = key.Split(':');
            if (parts.Length < 5 || !Guid.TryParseExact(parts[^1], "N", out var instance) ||
                parts[^2] != "" && !Guid.TryParseExact(parts[^2], "N", out _) ||
                extensions.Active.FirstOrDefault(entry => entry.Id == parts[1]) is not { } registry)
            {
                continue;
            }
            var id = string.Join(':', parts[2..^2]);
            if (registry.Windows.ContainsKey(id))
            {
                OpenNative(registry, id, parts[^2] == "" ? null : Guid.ParseExact(parts[^2], "N"), false, instance);
                if (nativeWindows.ContainsKey(key))
                {
                    restored = true;
                    waitingEditors.Remove(key);
                }
            }
        }
        if (restored)
        {
            Window.Workbench.RestoreEditors();
        }
    }

    private void AddNativeMenus(List<(string Path, Action Focus, Action? Create)> commands)
    {
        foreach (var registry in extensions.Active)
        {
            foreach (var (id, item) in registry.Windows)
            {
                commands.Add((item.Menu, () => OpenNative(registry, id, null, false),
                    () => OpenNative(registry, id, null, true)));
            }
            foreach (var (path, command) in registry.Commands)
            {
                commands.Add((path, () => _ = RunAsync(() =>
                {
                    if (!extensions.Active.Contains(registry))
                    {
                        return Task.CompletedTask;
                    }
                    var context = NativeContext(registry, "", null, Guid.NewGuid());
                    command(context);
                    return Task.CompletedTask;
                }), null));
            }
        }
    }

    private void OpenNative(DesktopExtensionRegistry registry, string id, Guid? asset, bool create, Guid? restore = null)
    {
        _ = RunAsync(() =>
        {
            if (!extensions.Active.Contains(registry) || !registry.Windows.TryGetValue(id, out var item))
            {
                throw new InvalidDataException(id);
            }
            var prefix = $"native:{registry.Id}:{id}:{asset:N}:";
            var key = create || restore is not null ? null : nativeWindows.FirstOrDefault(pair =>
                pair.Key.StartsWith(prefix, StringComparison.Ordinal) && pair.Value.Context.AssetId == asset).Key;
            var instance = restore ?? Guid.NewGuid();
            key ??= prefix + instance.ToString("N");
            var owner = workspace;
            var localKey = "closed:" + prefix;
            Control? control = null;
            Window.Workbench.OpenEditor(key, item.Menu.Split('/')[^1], () =>
            {
                var context = NativeContext(registry, key, asset, instance);
                context.LocalState = owner.Recall(key, create || restore is not null ? null : localKey);
                nativeWindows.Add(key, (registry, context));
                try
                {
                    control = registry.Decorate(item.Create(context));
                    return control;
                }
                catch
                {
                    nativeWindows.Remove(key);
                    context.Disconnect();
                    throw;
                }
            }, closed: () =>
            {
                if (nativeWindows.Remove(key, out var closed))
                {
                    owner.Remember(localKey, closed.Context.LocalState);
                    closed.Context.Disconnect();
                    EndWindowPreview(instance);
                    (control as IDisposable)?.Dispose();
                }
            });
            return Task.CompletedTask;
        });
    }

    private DesktopEditorContext NativeContext(DesktopExtensionRegistry registry, string key, Guid? asset, Guid instance)
    {
        var project = ProjectId;
        DesktopEditorContext? context = null;
        bool Active() => !Closing && ProjectId == project && extensions.Active.Contains(registry) &&
            (key.Length == 0 || nativeWindows.TryGetValue(key, out var item) && ReferenceEquals(item.Context, context));
        void Check()
        {
            if (!Active())
            {
                throw new InvalidOperationException(UiLanguage.Get("ScriptEditorToolStale"));
            }
        }

        EditorSnapshot Snapshot()
        {
            Check();
            return EditorSnapshot.From(Document, projectRevision);
        }
        EditorSelection Selection()
        {
            Check();
            return WindowSelection();
        }

        return context = new(instance, asset, Snapshot, Selection,
            (changes, previewOnly) => ApplyWindowChanges(changes, Active, instance, registry.Id, previewOnly),
            (id, target, create) =>
            {
                Check();
                OpenNative(registry, id, target, create);
            },
            () =>
            {
                Check();
                Window.Workbench.CloseEditor(key);
            }, undo =>
            {
                Check();
                return RestoreHistory(undo);
            })
        {
            Preferences = () =>
            {
                Check();
                return host.Settings.PluginPreferences;
            }
        };
    }

    private bool TryNativeInspector(Panel panel, InspectorBinding binding, ScriptComponent? component,
        Action<Panel, ScriptPort, InspectorFieldLayout?> draw, Action<InspectorRequest, InspectorPresentation> commit)
    {
        var registry = extensions.Active.FirstOrDefault(entry => entry.Handles(binding));
        if (registry is null)
        {
            return false;
        }
        var revision = projectRevision;
        var project = ProjectId;
        var view = Column();
        var used = new HashSet<string>();
        var fields = binding.Fields.ToDictionary(field => field.Id);
        var forms = buildingInspector is null ? defaultForms : pinnedForms.GetOrCreateValue(buildingInspector);
        var identity = (binding.Inputs.InstanceId, binding.Target);
        var standard = forms.Contains(identity);
        MenuItem? toggle = null;
        InspectorCard? owner = null;
        view.AttachedToVisualTree += (_, _) =>
        {
            owner = view.FindAncestorOfType<InspectorCard>();
            if (owner is not null)
            {
                toggle = owner.AddMenu("Properties", standard ? "InspectorCustom" : "InspectorStandard", ToggleForm);
                toggle.Name = "InspectorRestore";
            }
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            if (toggle is not null)
            {
                owner?.RemoveMenu(toggle);
                toggle = null;
                owner = null;
            }
        };

        void ToggleForm()
        {
            if (!extensions.Active.Contains(registry) || project != ProjectId || projectRevision != revision ||
                Closing || !view.IsAttachedToVisualTree())
            {
                return;
            }
            if (!forms.Add(identity))
            {
                forms.Remove(identity);
            }
            InspectSelection();
            RefreshPinnedInspectors();
        }

        if (standard)
        {
            LayoutFields(view, component, binding.Fields, draw, builtinId: binding.Inputs.InstanceId);
            panel.Children.Add(view);
            return true;
        }

        Control Property(string key)
        {
            if (!used.Add(key))
            {
                throw new InvalidDataException(key);
            }
            var container = Column();
            LayoutFields(container, component, [fields[key]], draw, builtinId: binding.Inputs.InstanceId, allFields: binding.Fields);
            return container;
        }

        Control Create(string? field, Func<DesktopInspectorContext, Control> factory)
        {
            var request = binding.Request(null, field, "native");
            var context = new DesktopInspectorContext(request, Property, (key, value) =>
            {
                if (!extensions.Active.Contains(registry) || project != ProjectId || projectRevision != revision ||
                    Closing || !view.IsAttachedToVisualTree() || !view.IsEffectivelyEnabled || ToolBusy)
                {
                    throw new InvalidOperationException(UiLanguage.Get("ScriptEditorToolStale"));
                }
                var result = new InspectorPresentation([new("native", "native", IsButton: true)], new() { [key] = value });
                binding.Validate(request, result, Document);
                commit(request, result);
            });
            return registry.Decorate(factory(context));
        }

        try
        {
            if (registry.Inspectors.TryGetValue((binding.Target, null), out var inspector))
            {
                view.Children.Add(Create(null, inspector));
            }
            foreach (var key in fields.Keys.Where(key => !used.Contains(key)))
            {
                if (registry.Inspectors.TryGetValue((binding.Target, key), out var drawer))
                {
                    view.Children.Add(Create(key, drawer));
                }
                else
                {
                    view.Children.Add(Property(key));
                }
            }
            panel.Children.Add(view);
            return true;
        }
        catch (Exception error)
        {
            panel.Children.Add(InspectorRow.Description(error.Message));
            return false;
        }
    }
}
