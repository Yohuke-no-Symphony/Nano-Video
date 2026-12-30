using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>Looks up registrations by compiled version. Instances of the same role share descriptors while keeping bindings, selection and state separate.</summary>
public sealed class InspectorCatalog
{
    private readonly Dictionary<(string Target, string? Field), InspectorRegistration> drawers = [];
    private readonly Dictionary<string, InspectorRegistration> editors = new(StringComparer.Ordinal);

    internal InspectorCatalog(IEnumerable<InspectorRegistration> registrations)
    {
        foreach (var registration in registrations)
        {
            if (registration.Drawer)
            {
                drawers.TryAdd((registration.Target, registration.Field), registration);
            }
            else
            {
                editors.TryAdd(registration.Target, registration);
            }
        }
    }

    public static string Target(EffectRole role) => $"{typeof(EffectInstance).FullName}/{role}";
    public bool HasRegistrations => drawers.Count + editors.Count > 0;

    public InspectorRegistration? Editor(string target, IEnumerable<string>? bases = null) =>
        editors.GetValueOrDefault(target) ?? bases?.Select(t => editors.GetValueOrDefault(t))
            .FirstOrDefault(item => item?.Inherit == true);

    public InspectorRegistration? Drawer(string target, ScriptPort port)
    {
        if (drawers.TryGetValue((target, port.DeclaredId ?? port.Id), out var exact) ||
            drawers.TryGetValue((target, port.Member), out exact))
        {
            return exact;
        }
        foreach (var attribute in Attributes(port))
        {
            if (drawers.TryGetValue((attribute, null), out var match) && match.Attribute)
            {
                return match;
            }
        }
        if (port.ValueType is not null && drawers.TryGetValue((port.ValueType, null), out var typed))
        {
            return typed;
        }
        return port.ValueBases?.Select(type => drawers.GetValueOrDefault((type, null)))
            .FirstOrDefault(match => match?.Inherit == true);
    }

    private static IEnumerable<string> Attributes(ScriptPort port)
    {
        if (port.Attributes is not null)
        {
            foreach (var name in port.Attributes)
            {
                yield return name;
            }
        }
        if (port.Minimum is not null || port.Maximum is not null)
        {
            yield return typeof(RangeAttribute).FullName!;
        }
        yield return typeof(InputAttribute).FullName!;
    }
}
