using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Uses script compilation metadata to complete attachment transactions without instantiating user code.</summary>
public sealed class ScriptComponentRules(IEnumerable<IComponentDeclaration> declarations)
{
    private readonly Dictionary<Guid, IComponentDeclaration> types = declarations.ToDictionary(type => type.ScriptId);

    public TimelineSequence Attach(TimelineSequence sequence, Guid owner, ScriptComponent component)
    {
        var prepared = Prepare(sequence, owner, Declaration(component.ScriptId), []);
        return Checked(ComponentEdits.Attach(prepared, owner, component), owner);
    }

    public TimelineSequence Rebind(TimelineSequence sequence, Guid owner, Guid id, Guid original, Guid next)
    {
        var changed = ComponentEdits.RebindScript(sequence, owner, id, original, next);
        changed = ComponentEdits.Change(changed, owner, id, script => script with { MissingDependency = false });
        return Checked(Prepare(changed, owner, Declaration(next), []), owner);
    }

    public TimelineSequence Remove(TimelineSequence sequence, Guid owner, Guid id) =>
        Checked(ComponentEdits.Remove(sequence, owner, id), owner);

    public TimelineSequence Enable(TimelineSequence sequence, Guid owner, Guid id, bool enabled)
    {
        var changed = ComponentEdits.Change(sequence, owner, id, item => item with
        {
            Enabled = enabled, MissingDependency = !enabled && item.MissingDependency
        });
        if (enabled)
        {
            var item = Host(changed, owner).MountedComponents.OfType<ScriptComponent>().Single(c => c.Id == id);
            _ = Declaration(item.ScriptId);
            return Checked(changed, owner);
        }
        return changed;
    }

    public string? AttachmentError(TimelineSequence sequence, Guid owner, Guid script)
    {
        if (types.TryGetValue(script, out var type) && type.RequiredTypes.Length == 0 &&
            type.MultiplicityGroup is null)
        {
            return null;
        }
        try
        {
            _ = Attach(sequence, owner, new(Guid.NewGuid(), script));
            return null;
        }
        catch (InvalidOperationException error)
        {
            return error.Message;
        }
    }

    public void Validate(IComponentHost host)
    {
        var groups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in host.MountedComponents.OfType<ScriptComponent>())
        {
            if (!types.TryGetValue(component.ScriptId, out var declaration))
            {
                continue;
            }
            if (declaration.MultiplicityGroup is { } group && !groups.Add(group))
            {
                throw new InvalidOperationException(LanguageCatalog.Format("ScriptDuplicateComponent", group));
            }
            if (!component.MissingDependency || component.Enabled)
            {
                foreach (var dependency in declaration.RequiredTypes)
                {
                    if (!Present(host, dependency))
                    {
                        throw Missing(declaration.TypeName, dependency);
                    }
                }
            }
        }
    }

    internal Clip DeactivateMissing(Clip clip)
    {
        // An invalid text component may feed another component. Propagate invalidity through all dependents and retain parameters and references.
        while (true)
        {
            var unavailable = clip.Components.Where(item => !item.MissingDependency &&
                types.TryGetValue(item.ScriptId, out var type) &&
                type.RequiredTypes.Any(required => !Present(clip, required))).Select(item => item.Id).ToHashSet();
            if (unavailable.Count == 0)
            {
                return clip;
            }
            clip = clip with
            {
                Components = clip.Components.Select(item => unavailable.Contains(item.Id)
                    ? item with { Enabled = false, MissingDependency = true } : item).ToArray()
            };
        }
    }

    private TimelineSequence Checked(TimelineSequence sequence, Guid owner)
    {
        Validate(Host(sequence, owner));
        return sequence;
    }

    private TimelineSequence Prepare(TimelineSequence sequence, Guid owner, IComponentDeclaration declaration,
        HashSet<Guid> visiting)
    {
        if (!visiting.Add(declaration.ScriptId))
        {
            throw new InvalidOperationException(LanguageCatalog.Format("ScriptDependencyCycle", declaration.TypeName));
        }
        foreach (var name in declaration.RequiredTypes)
        {
            var host = Host(sequence, owner);
            if (Present(host, name))
            {
                continue;
            }
            var required = types.Values.FirstOrDefault(item => item.TypeName == name);
            if (required is not null)
            {
                sequence = Prepare(sequence, owner, required, visiting);
                sequence = ComponentEdits.Attach(sequence, owner, new(Guid.NewGuid(), required.ScriptId));
                continue;
            }
            var effect = ComponentCatalog.All.FirstOrDefault(item => item.Role.ToString() == name);
            if (host is Track track && effect?.CanAttach(track) == true)
            {
                sequence = ClipComponents.Attach(sequence, owner, effect.Create(Guid.NewGuid()));
                continue;
            }
            if (host is not Clip clip)
            {
                throw Missing(declaration.TypeName, name);
            }
            if (clip.Kind == ClipKind.Empty)
            {
                var kind = name == typeof(TextContent).FullName || name == "Text" ? ClipKind.Text :
                    name == typeof(ShapeContent).FullName || name == "Shape" ? ClipKind.Shape : effect?.Requires;
                ContentComponent? content = kind switch
                {
                    ClipKind.Text => new TextContent { Text = new("") },
                    ClipKind.Shape => new ShapeContent { Shape = new() },
                    _ => null
                };
                if (content is not null)
                {
                    sequence = ClipComponents.ReplaceContent(sequence, owner, content);
                    if (effect is null)
                    {
                        continue;
                    }
                    clip = ClipComponents.GetClip(sequence, owner);
                }
            }
            if (effect is not null && effect.Compatible(clip.Kind))
            {
                sequence = ClipComponents.Attach(sequence, owner, effect.Create(Guid.NewGuid()));
                continue;
            }
            throw Missing(declaration.TypeName, name);
        }
        visiting.Remove(declaration.ScriptId);
        return sequence;
    }

    private bool Present(IComponentHost host, string name)
    {
        foreach (var item in host.MountedComponents)
        {
            if (item is ScriptComponent { MissingDependency: true } or EffectInstance { MissingDependency: true })
            {
                continue;
            }
            if (item is ScriptComponent script && types.TryGetValue(script.ScriptId, out var type) &&
                (type.TypeName == name || type.BaseTypes.Contains(name)))
            {
                return true;
            }
            if (item.GetType().FullName == name ||
                item is ClipTransform && name == "Transform" ||
                item is ContentComponent content && (ComponentCatalog.SourceName(content.Kind) == name ||
                    name == typeof(ContentComponent).FullName) ||
                item is EffectInstance effect && effect.Role.ToString() == name)
            {
                return true;
            }
        }
        return false;
    }

    private IComponentDeclaration Declaration(Guid id) => types.GetValueOrDefault(id) ??
        throw new InvalidOperationException(LanguageCatalog.Get("ScriptComponentMissing"));

    private static IComponentHost Host(TimelineSequence sequence, Guid owner) =>
        (IComponentHost?)sequence.Tracks.FirstOrDefault(t => t.Id == owner) ?? ClipComponents.GetClip(sequence, owner);

    private static InvalidOperationException Missing(string type, string dependency) =>
        new(LanguageCatalog.Format("ScriptMissingDependency", type, dependency));
}
