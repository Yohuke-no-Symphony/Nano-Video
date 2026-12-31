using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Emit;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

internal sealed class CompiledScript : IDisposable
{
    private readonly AssemblyLoadContext? context;
    private readonly ScriptAnalysis analysis;
    private readonly Func<FrameContext, double, object>? legacy;
    private readonly Type? node;
    private readonly MethodInfo? evaluate;
    private readonly MethodInfo? plan;
    private readonly Dictionary<string, PropertyInfo> properties = [];
    private readonly Dictionary<string, CompiledComponentField> structured = [];
    private readonly Dictionary<(Guid Instance, Guid Owner, string? Path),
        (IDisposable Resource, IReadOnlyDictionary<string, Guid> Objects)> prepared = [];
    private readonly Guid scriptId;
    private readonly string? version;

    internal CompiledScript(ScriptBuild project, Guid id, Assembly assembly)
    {
        Source = "";
        scriptId = id;
        version = project.Key;
        var entry = project.Files[id];
        analysis = entry.Analysis ?? new([], [ScriptDiagnostic.Localized("VM2005", "ScriptMenuRequired", 1, 1, true)], false);
        if (!analysis.Success)
        {
            return;
        }
        var typeName = entry.TypeName!;
        node = assembly.GetType(typeName, throwOnError: true)!;
        if (analysis.IsEditorTool)
        {
            plan = node.GetMethod("Plan", [typeof(EditorSnapshot), typeof(EditorSelection)])!;
            return;
        }
        evaluate = analysis.IsComponent
            ? node.GetMethod("Evaluate", [typeof(FrameContext), typeof(ComponentInputs)])!
            : node.GetMethod("Evaluate", [typeof(FrameContext)])!;
        foreach (var port in analysis.Ports)
        {
            properties.Add(port.Id, node.GetProperty(port.Member)!);
            if (!port.IsOutput && port.Type is "Boolean" or "String" or "Enum" or "Composite" or "List")
            {
                structured.Add(port.Id, new(node, port));
            }
        }
    }

    internal CompiledScript(string source)
    {
        context = new(null, isCollectible: true);
        Source = source;
        var script = new ScriptCompilation(source);
        using var image = new MemoryStream();
        using var symbols = new MemoryStream();
        PrefixLines = script.Target.SyntaxTree.GetText().ToString()[..script.PrefixLength].Count(c => c == '\n');
        var result = script.Compilation.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        analysis = script.Analyze(result.Diagnostics);
        if (analysis.IsComponent || analysis.IsEditorTool)
        {
            var issue = analysis.IsEditorTool
                ? ScriptDiagnostic.Localized("VM2022", "ScriptEditorToolMissing", 1, 1, true)
                : ScriptDiagnostic.Localized("VM2011", "ScriptComponentMissing", 1, 1, true);
            analysis = analysis with
            {
                Diagnostics = [.. analysis.Diagnostics, issue]
            };
            return;
        }
        if (!result.Success || !analysis.Success)
        {
            return;
        }

        image.Position = 0;
        symbols.Position = 0;
        var typeName = script.ClassStart is null ? "Node" :
            script.Model.GetDeclaredSymbol(script.Target)!.ToDisplayString();
        node = context.LoadFromStream(image, symbols).GetType(typeName, throwOnError: true)!;
        evaluate = node.GetMethod("Evaluate")!;
        if (analysis.IsMethodBody)
        {
            legacy = evaluate.CreateDelegate<Func<FrameContext, double, object>>();
            return;
        }
        foreach (var port in analysis.Ports)
        {
            properties.Add(port.Id, node.GetProperty(port.Member)!);
        }
    }

    internal string Source { get; }
    internal int PrefixLines { get; }

    internal ScriptResult Execute(ScriptRequest request)
    {
        if (plan is not null && request.Editor is { } snapshot && request.Selection is { } selection)
        {
            if (!selection.IsValidFor(snapshot))
            {
                return ScriptResult.Failure("VM2024", LanguageCatalog.Get("ScriptEditorToolInput"));
            }
            if (plan.Invoke(Activator.CreateInstance(node!), [snapshot, selection]) is not EditorChangeSet changes ||
                !changes.IsValidFor(snapshot))
            {
                return ScriptResult.Failure("VM2023", LanguageCatalog.Get("ScriptEditorToolResult"));
            }
            return new(null, [], analysis.Diagnostics) { Changes = changes };
        }
        if (evaluate is null)
        {
            return new(null, [], analysis.Diagnostics);
        }
        if (request.Component is { } component)
        {
            return ExecuteComponent(request.Frame, component, request.Simulation);
        }
        var numbers = new Dictionary<string, double>();
        var vectors = new Dictionary<string, Vector2>();
        var triples = new Dictionary<string, Vector3>();
        var layers = new Dictionary<string, DrawCommand[]>();
        if (legacy is not null)
        {
            var value = legacy(request.Frame, request.Energy);
            switch (value)
            {
                case VideoTime time:
                    numbers["value"] = time.TotalSeconds;
                    break;
                case byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal:
                    numbers["value"] = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    break;
                case DrawCommand command:
                    layers["layer"] = [command];
                    break;
                case IEnumerable<DrawCommand> commands:
                    layers["layer"] = commands.ToArray();
                    break;
                default:
                    return ScriptResult.Failure("VM1001", LanguageCatalog.Get("ScriptReturnType"));
            }
        }
        else
        {
            var instance = Activator.CreateInstance(node!);
            foreach (var port in analysis.Ports.Where(port => !port.IsOutput))
            {
                if (port.Type == "Series")
                {
                    properties[port.Id].SetValue(instance, request.Series?.GetValueOrDefault(port.Id) ?? []);
                    continue;
                }
                if (port.Type == "Vector3")
                {
                    var triple = request.Vectors3?.GetValueOrDefault(port.Id,
                        port.ExtendedDefaultValue?.Vector3 ?? default) ?? port.ExtendedDefaultValue?.Vector3 ?? default;
                    if (!triple.IsFinite || !WithinRange(new(triple), port))
                    {
                        return ScriptResult.Failure("VM1004", LanguageCatalog.Format("ScriptInputOutsideRange", port.Name));
                    }
                    properties[port.Id].SetValue(instance, triple);
                    continue;
                }
                if (port.IsVectorInput)
                {
                    var vector = request.Vectors?.TryGetValue(port.Id, out var value) == true
                        ? value : port.VectorDefaultValue.GetValueOrDefault();
                    if (!vector.IsFinite || vector.X < port.Minimum || vector.X > port.Maximum ||
                        vector.Y < port.Minimum || vector.Y > port.Maximum)
                    {
                        return ScriptResult.Failure("VM1004", LanguageCatalog.Format("ScriptInputOutsideRange", port.Name));
                    }
                    properties[port.Id].SetValue(instance, vector);
                    continue;
                }
                var input = request.Inputs?.GetValueOrDefault(port.Id, port.DefaultValue)
                    ?? (port.Id == "energy" ? request.Energy : port.DefaultValue);
                if (!double.IsFinite(input) || input < port.Minimum || input > port.Maximum)
                {
                    return ScriptResult.Failure("VM1004", LanguageCatalog.Format("ScriptInputOutsideRange", port.Name));
                }
                properties[port.Id].SetValue(instance, port.ValueType == typeof(VideoTime).FullName
                    ? (object)VideoTime.FromSeconds(input) : input);
            }
            evaluate.Invoke(instance, [request.Frame]);
            foreach (var port in analysis.Ports.Where(port => port.IsOutput))
            {
                var value = properties[port.Id].GetValue(instance);
                if (value is double number)
                {
                    numbers[port.Id] = number;
                }
                else if (value is VideoTime time)
                {
                    numbers[port.Id] = time.TotalSeconds;
                }
                else if (value is Vector2 vector)
                {
                    vectors[port.Id] = vector;
                }
                else if (value is Vector3 triple)
                {
                    triples[port.Id] = triple;
                }
                else if (value is DrawCommand[] commands)
                {
                    layers[port.Id] = commands;
                }
                else
                {
                    return ScriptResult.Failure("VM1001", LanguageCatalog.Format("ScriptMissingOutput", port.Name));
                }
            }
        }
        if (triples.Values.Any(value => !value.IsFinite) || vectors.Values.Any(value => !value.IsFinite) ||
            numbers.Values.Any(value => !double.IsFinite(value)) ||
            layers.Values.SelectMany(layer => layer)
            .Any(command => command is null || !float.IsFinite(command.X) || !float.IsFinite(command.Y)
                || !float.IsFinite(command.Width) || !float.IsFinite(command.Height)))
        {
            return ScriptResult.Failure("VM1001", LanguageCatalog.Get("ScriptInvalidOutput"));
        }
        return new(numbers.Count == 0 ? null : numbers.Values.First(), layers.Values.FirstOrDefault() ?? [], analysis.Diagnostics)
        {
            Outputs = numbers,
            Vectors = vectors,
            Vectors3 = triples,
            Layers = layers
        };
    }

    private ScriptResult ExecuteComponent(FrameContext frame, ComponentInputs inputs, SimulationBatch? batch)
    {
        // Start ordinary components and replays with fresh objects. Only explicitly saved simulation state survives across requests.
        var instance = Activator.CreateInstance(node!)!;
        SimulationSnapshot? snapshot = null;
        if (batch is not null)
        {
            if (instance is not IStatefulComponent simulation || batch.Key.Version != version ||
                batch.Key.ScriptId != scriptId || batch.Key.Rate != analysis.Component?.SimulationRate ||
                !batch.Key.Matches(inputs) || batch.Before is { } previous && previous.Key != batch.Key ||
                batch.Before is null && batch.Steps.Length == 0)
            {
                return ScriptResult.Failure("VM2017", LanguageCatalog.Get("ScriptSimulationState"));
            }
            var index = batch.Before?.Step ?? -1;
            if (batch.Before is { } before)
            {
                simulation.RestoreState(before.State);
            }
            foreach (var step in batch.Steps)
            {
                index++;
                if (step.Frame.FrameIndex != index || step.Frame.FrameRate != batch.Key.Rate ||
                    !batch.Key.Matches(step.Inputs))
                {
                    return ScriptResult.Failure("VM2017", LanguageCatalog.Get("ScriptSimulationState"));
                }
                if (BindInputs(instance, step.Inputs, out var sample, frame.AssetDatabase) is { } error)
                {
                    return error;
                }
                if (index == 0)
                {
                    simulation.Initialize(step.Frame with { AssetDatabase = frame.AssetDatabase }, sample);
                }
                else
                {
                    simulation.Advance(step.Frame with { AssetDatabase = frame.AssetDatabase }, sample,
                        batch.Key.Rate.Denominator / (double)batch.Key.Rate.Numerator);
                }
            }
            if (simulation.CaptureState() is not { } state)
            {
                return ScriptResult.Failure("VM2017", LanguageCatalog.Get("ScriptSimulationState"));
            }
            // Evaluate may write output fields or reuse the script's byte array. Capture simulation state before reading this frame's outputs.
            snapshot = new(batch.Key, index, [.. state]);
            if (!batch.Present)
            {
                return new(null, [], analysis.Diagnostics) { Simulation = snapshot };
            }
        }
        if (BindInputs(instance, inputs, out var preparedInputs, frame.AssetDatabase) is { } failure)
        {
            return failure;
        }
        var writer = new RigParameterWriter(preparedInputs);
        List<MaterialParameterWrite>? materialWrites = preparedInputs.Materials.IsDefaultOrEmpty ? null : [];
        var evaluation = preparedInputs with
        {
            Commands = writer,
            Materials = materialWrites is null ? [] :
                [.. preparedInputs.Materials.Select(slot => slot with { Writes = materialWrites })]
        };
        evaluate!.Invoke(instance, [frame, evaluation]);
        var outputs = new Dictionary<string, PropertyValue>();
        foreach (var port in analysis.Ports.Where(port => port.IsOutput))
        {
            var value = properties[port.Id].GetValue(instance) switch
            {
                double number => new PropertyValue(number),
                VideoTime time => new PropertyValue(time.TotalSeconds),
                Vector2 vector => new PropertyValue(vector),
                Vector3 triple => new PropertyValue(triple),
                uint color => ComponentColor.Unpack(color),
                _ => default
            };
            if (!value.IsValid)
            {
                return ScriptResult.Failure("VM1001", LanguageCatalog.Get("ScriptInvalidOutput"));
            }
            outputs.Add(port.Id, value);
        }
        return new(null, [], analysis.Diagnostics)
        {
            ComponentOutputs = outputs,
            Simulation = snapshot,
            MaterialWrites = materialWrites is { Count: > 0 } ? [.. materialWrites] : null,
            AnimatorWrites = writer.Writes.Count == 0 ? null : [.. writer.Writes]
        };
    }

    internal ScriptResult Click(InspectorRequest request)
    {
        var instance = Activator.CreateInstance(node!)!;
        if (BindInputs(instance, request.Inputs, out _, null) is { } error)
        {
            return error;
        }
        node!.GetMethod(request.Action!, Type.EmptyTypes)!.Invoke(instance, null);
        var changes = new Dictionary<string, InspectorValue>();
        foreach (var port in analysis.Ports.Where(port => !port.IsOutput))
        {
            var field = structured.GetValueOrDefault(port.Id) ?? new CompiledComponentField(node, port);
            field.Collect(instance, request, changes);
        }
        return new(null, [], analysis.Diagnostics) { Inspector = new([], changes) };
    }

    private ScriptResult? BindInputs(object instance, ComponentInputs inputs, out ComponentInputs preparedInputs,
        AssetReader? assets)
    {
        preparedInputs = inputs;
        var parameters = new Dictionary<string, PropertyValue>(inputs.Parameters);
        foreach (var port in analysis.Ports)
        {
            if (port.ComponentDefault is not { } fallback)
            {
                continue;
            }
            var value = parameters.TryGetValue(port.Id, out var parameter) ? parameter :
                port.IsNumericInput && inputs.Music.TryGetValue(port.Id, out var signal) ? new PropertyValue(signal) : fallback;
            if (!value.IsValid || value.Count != fallback.Count || !WithinRange(value, port))
            {
                return ScriptResult.Failure("VM1004", LanguageCatalog.Format("ScriptInputOutsideRange", port.Name));
            }
            parameters[port.Id] = value;
        }
        var resources = assets is null ? null : Resources(inputs, assets);
        foreach (var port in analysis.Ports.Where(port => !port.IsOutput))
        {
            if (structured.TryGetValue(port.Id, out var field))
            {
                field.Assign(instance, inputs, parameters);
                continue;
            }
            object argument = port.Type switch
            {
                "Series" => inputs.Series.GetValueOrDefault(port.Id) ?? [],
                "Object" => inputs.Objects.GetValueOrDefault(port.Id),
                "Color" => ComponentColor.Pack(parameters[port.Id]),
                "Vector2" => parameters[port.Id].Vector,
                "Vector3" => parameters[port.Id].Vector3,
                "Number" when port.ValueType == typeof(VideoTime).FullName =>
                    (object)VideoTime.FromSeconds(parameters[port.Id].Scalar),
                _ => parameters[port.Id].Scalar
            };
            properties[port.Id].SetValue(instance, argument);
        }
        preparedInputs = inputs with { Parameters = parameters, Resources = resources };
        return null;
    }

    private IDisposable? Resources(ComponentInputs inputs, AssetReader assets)
    {
        if (!typeof(IComponentPreparation).IsAssignableFrom(node))
        {
            return null;
        }
        var key = (inputs.InstanceId, inputs.ObjectId, inputs.InstancePath);
        if (prepared.TryGetValue(key, out var cached))
        {
            if (cached.Objects.Count == inputs.Objects.Count &&
                cached.Objects.All(pair => inputs.Objects.TryGetValue(pair.Key, out var id) && id == pair.Value))
            {
                return cached.Resource;
            }
            prepared.Remove(key);
            cached.Resource.Dispose();
        }
        var component = (IComponentPreparation)Activator.CreateInstance(node!)!;
        var context = new ComponentPreparationContext(version!, scriptId, inputs.InstanceId, inputs.ObjectId, inputs.InstancePath)
        {
            AssetDatabase = assets, Objects = new Dictionary<string, Guid>(inputs.Objects).AsReadOnly()
        };
        var resource = component.Prepare(context) ??
            throw new InvalidOperationException(LanguageCatalog.Get("ScriptMissingResources"));
        prepared.Add(key, (resource, context.Objects));
        return resource;
    }

    internal static bool WithinRange(PropertyValue value, ScriptPort port)
    {
        for (var i = 0; i < value.Count; i++)
        {
            var channel = value[i];
            if (channel < port.Minimum || channel > port.Maximum || port.Type == "Color" && channel is < 0 or > 1)
            {
                return false;
            }
        }
        return true;
    }

    public void Dispose()
    {
        List<Exception>? errors = null;
        foreach (var (resource, _) in prepared.Values)
        {
            try
            {
                resource.Dispose();
            }
            catch (Exception error)
            {
                (errors ??= []).Add(error);
            }
        }
        prepared.Clear();
        context?.Unload();
        if (errors is not null)
        {
            throw new AggregateException(errors);
        }
    }
}
