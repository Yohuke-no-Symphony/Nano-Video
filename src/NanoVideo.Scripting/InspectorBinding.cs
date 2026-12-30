using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

/// <summary>Field snapshot shared by built-in and project components. Inputs are read only when binding an inspector or performing an action.</summary>
public sealed class InspectorBinding
{
    private InspectorBinding(string target, ScriptPort[] fields, ComponentInputs inputs, string[] bases)
    {
        Target = target;
        Fields = fields;
        Inputs = inputs;
        Bases = bases;
        Expanded = ComponentValues.Expand(fields, inputs.Fields, includeGroups: true).ToArray();
    }

    public string Target { get; }
    public string[] Bases { get; }
    public ScriptPort[] Fields { get; }
    public ScriptPort[] Expanded { get; }
    public ComponentInputs Inputs { get; }
    private Dictionary<string, ScriptPort>? byKey;
    private Dictionary<string, ScriptPort> ByKey => byKey ??= Expanded.ToDictionary(port => port.Id);

    /// <summary>Identifies manual values and bindings in older instances that require preservation and author review without changing the project.</summary>
    public bool HasIncompatibleInputs(ScriptComponent component)
    {
        return component.Parameters.Any(pair => !ByKey.TryGetValue(pair.Key, out var port) ||
                port.ComponentDefault?.Count != pair.Value.Count || !pair.Value.IsValid ||
                !CompiledScript.WithinRange(pair.Value, port)) ||
            component.Music.Keys.Any(key => ByKey.GetValueOrDefault(key)?.IsNumericInput != true) ||
            component.Series.Keys.Any(key => ByKey.GetValueOrDefault(key)?.Type != "Series") ||
            component.Objects.Keys.Any(key => ByKey.GetValueOrDefault(key)?.Type != "Object") ||
            component.Curves.Any(curve => !ByKey.TryGetValue(curve.Property, out var port) ||
                port.ComponentDefault is not { } value || curve.Keys.Length > 0 && value.Count != curve.Channels) ||
            component.Fields is { } fields && (fields.Values.Any(item => !ByKey.TryGetValue(item.Key, out var port) ||
                !ComponentValues.Valid(port, item.Value)) || fields.Lists.Keys.Any(key => ByKey.GetValueOrDefault(key)?.Type != "List"));
    }

    public static InspectorBinding ForScript(ComponentSchema schema, ScriptComponent component, Guid owner)
    {
        if (schema.ScriptId != component.ScriptId)
        {
            throw new ArgumentException(nameof(component));
        }
        return new(schema.TypeName, [.. schema.InspectorInputs], new(component.Id, owner)
        {
            Parameters = component.Parameters, Objects = component.Objects, Series = component.Series, Fields = component.Fields
        }, schema.BaseTypes);
    }

    public static InspectorBinding ForBuiltin(string target, Guid owner, Guid instance, ComponentParameter[] fields,
        IReadOnlyDictionary<string, PropertyValue> values, Func<string, string> translate)
    {
        var ports = fields.Select(field =>
        {
            var vector = field.Default.Count == 2;
            var triple = field.Default.Count == 3;
            return new ScriptPort(field.Key, translate(field.LabelId), vector ? "Vector2" : triple ? "Vector3" : "Number",
                false, field.Key, vector || triple ? 0 : field.Default.Scalar, field.Minimum, field.Maximum)
            {
                ValueType = vector ? typeof(Vector2).FullName : triple ? typeof(Vector3).FullName : "double",
                ExtendedDefaultValue = triple ? field.Default : null,
                VectorDefaultValue = vector ? field.Default.Vector : null
            };
        }).ToArray();
        return new(target, ports, new(instance, owner) { Parameters = values }, []);
    }

    public IEnumerable<InspectorRequest> Drawers(InspectorCatalog catalog)
    {
        if (!catalog.HasRegistrations)
        {
            yield break;
        }
        foreach (var request in Walk(Target, Fields))
        {
            yield return request;
        }

        IEnumerable<InspectorRequest> Walk(string owner, IEnumerable<ScriptPort> fields)
        {
            foreach (var port in fields)
            {
                if (catalog.Drawer(owner, port) is { } registration)
                {
                    yield return Request(registration, port.Id);
                }
                if (port is { Children: not null, ValueType: { } type })
                {
                    foreach (var child in Walk(type, ComponentValues.Children(port, Inputs.Fields)))
                    {
                        yield return child;
                    }
                }
            }
        }
    }

    public InspectorRequest Request(InspectorRegistration? registration, string? field = null, string? action = null,
        Guid? buttonSource = null)
    {
        var values = new Dictionary<string, InspectorValue>();
        // Give each drawer only its field subtree to avoid resending large lists for every element.
        var fields = field is null ? Expanded : ComponentValues.Expand([ByKey[field]], Inputs.Fields, includeGroups: true);
        foreach (var port in fields)
        {
            values[port.Id] = port.ComponentDefault is { } initial ?
                new(Number: Inputs.Parameters.TryGetValue(port.Id, out var saved) && saved.Count == initial.Count
                    ? saved : initial) : port.Type switch
            {
                "Object" => new(Reference: Inputs.Objects.GetValueOrDefault(port.Id)),
                "Series" => new(Series: Inputs.Series.GetValueOrDefault(port.Id) ?? []),
                "Boolean" or "Enum" or "String" => new(Literal: ComponentValues.Read(Inputs.Fields, port)),
                _ => new()
            };
        }
        var snapshot = buttonSource.HasValue ? Inputs : new ComponentInputs(Inputs.InstanceId, Inputs.ObjectId);
        return new(Target, snapshot, values)
        {
            Registration = registration, Field = field, Action = action, ButtonSource = buttonSource
        };
    }

    public void Validate(InspectorRequest request, InspectorPresentation proposal, ProjectDocument? document = null)
    {
        if (request.Target != Target || request.Inputs.InstanceId != Inputs.InstanceId ||
            request.Inputs.ObjectId != Inputs.ObjectId || !proposal.ValidFor(request))
        {
            throw new InvalidDataException(LanguageCatalog.Get("InspectorResultInvalid"));
        }
        foreach (var (key, value) in proposal.Changes)
        {
            if (!ByKey.TryGetValue(key, out var port))
            {
                throw new InvalidDataException(LanguageCatalog.Get("InspectorResultInvalid"));
            }
            var valid = value switch
            {
                { Number: { } number, Literal: null, Reference: null, Series: null } =>
                    port.ComponentDefault?.Count == number.Count && number.IsValid && CompiledScript.WithinRange(number, port),
                { Number: null, Literal: { } text, Reference: null, Series: null } =>
                    port.LiteralDefault is not null && ComponentValues.Valid(port, text),
                { Number: null, Literal: null, Reference: { } id, Series: null } => port.Type == "Object" &&
                    (id == Guid.Empty || document is not null && ComponentObjects.Accepts(port.ObjectKind, document, id)),
                { Number: null, Literal: null, Reference: null, Series: { } series } =>
                    port.Type == "Series" && series.All(float.IsFinite),
                _ => false
            };
            if (!valid)
            {
                throw ComponentValues.Invalid(port);
            }
        }
    }

    public ScriptComponent Apply(ScriptComponent component, InspectorRequest request, InspectorPresentation proposal,
        ProjectDocument? document = null)
    {
        if (component.Id != Inputs.InstanceId)
        {
            throw new InvalidDataException(LanguageCatalog.Get("InspectorResultInvalid"));
        }
        Validate(request, proposal, document);
        foreach (var (key, value) in proposal.Changes)
        {
            if (value.Number is { } number)
            {
                component = component with { Parameters = new(component.Parameters) { [key] = number } };
            }
            else if (value.Literal is { } literal)
            {
                component = ComponentValues.Set(component, ByKey[key], literal);
            }
            else if (value.Series is { } series)
            {
                component = component with { Series = new(component.Series) { [key] = [.. series] } };
            }
            else if (value.Reference is { } id)
            {
                var objects = new Dictionary<string, Guid>(component.Objects);
                if (id != Guid.Empty)
                {
                    objects[key] = id;
                }
                else
                {
                    objects.Remove(key);
                }
                component = component with { Objects = objects };
            }
        }
        return component;
    }
}
