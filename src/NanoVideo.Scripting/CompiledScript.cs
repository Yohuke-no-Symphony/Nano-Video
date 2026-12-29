using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Emit;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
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
    private readonly Dictionary<(Guid Instance, Guid Owner, string? Path), IDisposable> prepared = [];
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
            return ExecuteComponent(request.Frame, component);
        }
        var numbers = new Dictionary<string, double>();
        var vectors = new Dictionary<string, Vector2>();
        var layers = new Dictionary<string, DrawCommand[]>();
        if (legacy is not null)
        {
            var value = legacy(request.Frame, request.Energy);
            switch (value)
            {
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
                properties[port.Id].SetValue(instance, input);
            }
            evaluate.Invoke(instance, [request.Frame]);
            foreach (var port in analysis.Ports.Where(port => port.IsOutput))
            {
                var value = properties[port.Id].GetValue(instance);
                if (value is double number)
                {
                    numbers[port.Id] = number;
                }
                else if (value is Vector2 vector)
                {
                    vectors[port.Id] = vector;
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
        if (vectors.Values.Any(value => !value.IsFinite) || numbers.Values.Any(value => !double.IsFinite(value)) ||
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
            Layers = layers
        };
    }

    private ScriptResult ExecuteComponent(FrameContext frame, ComponentInputs inputs)
    {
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
        // 仅共享显式准备的资源。准备阶段和每帧求值都使用独立对象，倒拖时不会沿用上次求值留下的字段。
        var resources = Resources(inputs);
        var instance = Activator.CreateInstance(node!);
        foreach (var port in analysis.Ports.Where(port => !port.IsOutput))
        {
            object argument = port.Type switch
            {
                "Series" => inputs.Series.GetValueOrDefault(port.Id) ?? [],
                "Object" => inputs.Objects.GetValueOrDefault(port.Id),
                "Color" => ComponentColor.Pack(parameters[port.Id]),
                "Vector2" => parameters[port.Id].Vector,
                _ => parameters[port.Id].Scalar
            };
            properties[port.Id].SetValue(instance, argument);
        }
        evaluate!.Invoke(instance, [frame, inputs with { Parameters = parameters, Resources = resources }]);
        var outputs = new Dictionary<string, PropertyValue>();
        foreach (var port in analysis.Ports.Where(port => port.IsOutput))
        {
            var value = properties[port.Id].GetValue(instance) switch
            {
                double number => new PropertyValue(number),
                Vector2 vector => new PropertyValue(vector),
                uint color => ComponentColor.Unpack(color),
                _ => default
            };
            if (!value.IsValid)
            {
                return ScriptResult.Failure("VM1001", LanguageCatalog.Get("ScriptInvalidOutput"));
            }
            outputs.Add(port.Id, value);
        }
        return new(null, [], analysis.Diagnostics) { ComponentOutputs = outputs };
    }

    private IDisposable? Resources(ComponentInputs inputs)
    {
        if (!typeof(IComponentPreparation).IsAssignableFrom(node))
        {
            return null;
        }
        var key = (inputs.InstanceId, inputs.ObjectId, inputs.InstancePath);
        if (!prepared.TryGetValue(key, out var resources))
        {
            var component = (IComponentPreparation)Activator.CreateInstance(node!)!;
            resources = component.Prepare(new(version!, scriptId, inputs.InstanceId, inputs.ObjectId, inputs.InstancePath)) ??
                throw new InvalidOperationException(LanguageCatalog.Get("ScriptMissingResources"));
            prepared.Add(key, resources);
        }
        return resources;
    }

    private static bool WithinRange(PropertyValue value, ScriptPort port)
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
        foreach (var resource in prepared.Values)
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
