using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class LayerEffectConnection : ObservableObject
{
    private readonly ComponentSchema? schema;
    private readonly DriverSource[] music;
    private readonly ScriptPort[] inputs;
    private readonly ScriptPort[] outputs;
    private readonly DriverOperation[] operations =
        [DriverOperation.Multiply, DriverOperation.Add, DriverOperation.Replace];
    private readonly Guid componentId = Guid.NewGuid();

    [ObservableProperty]
    private int inputIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesMusic))]
    private int musicIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Targets))]
    private int outputIndex;

    [ObservableProperty]
    private int targetIndex;

    [ObservableProperty]
    private int operationIndex;

    [ObservableProperty]
    private decimal inputMin;

    [ObservableProperty]
    private decimal inputMax = 1;

    [ObservableProperty]
    private decimal outputMin;

    [ObservableProperty]
    private decimal outputMax = 1;

    [ObservableProperty]
    private decimal attack;

    [ObservableProperty]
    private decimal release;

    public LayerEffectConnection(ComponentSchema? schema, DriverSource[] music, Action changed)
    {
        this.schema = schema;
        this.music = music;
        inputs = schema?.InspectorInputs.Where(input => input.IsNumericInput).ToArray() ?? [];
        outputs = schema?.InspectorOutputs.Where(output => output.Type is "Number" or "Vector2").ToArray() ?? [];
        Title = schema?.MenuPath ?? UiLanguage.Get("LayerEffectDirect");
        Inputs = inputs.Select(input => input.DisplayName).ToArray();
        Outputs = outputs.Select(output => output.DisplayName).ToArray();
        Music = [UiLanguage.Get("SequenceUnbound"), .. music.Select(item => item.Label)];
        Operations = operations.Select(operation => UiLanguage.Get("Driver" + operation)).ToArray();
        musicIndex = schema == null && music.Length != 0 ? 1 : 0;
        PropertyChanged += (_, _) => changed();
    }

    public string Title { get; }
    public string[] Music { get; }
    public string[] Inputs { get; }
    public string[] Outputs { get; }
    public string[] Operations { get; }
    public bool IsComponent => schema != null;
    public bool CanMap => !IsComponent || inputs.Length > 0;
    public bool UsesMusic => MusicIndex > 0;
    public string[] Targets => Properties.Select(property => UiLanguage.Get("Channel" + property)).ToArray();

    private string[] Properties =>
        OutputIndex >= 0 && OutputIndex < outputs.Length && outputs[OutputIndex].Type == "Vector2"
            ? [nameof(ClipTransform.Position), nameof(ClipTransform.Scale), nameof(ClipTransform.Anchor)]
            : [nameof(ClipTransform.Opacity), nameof(ClipTransform.Rotation)];

    partial void OnOutputIndexChanged(int value) => TargetIndex = 0;

    public void Compose(List<ScriptComponent> components, Dictionary<string, List<PropertyDriver>> drivers)
    {
        if (TargetIndex < 0 || TargetIndex >= Properties.Length || OperationIndex < 0 ||
            OperationIndex >= operations.Length || IsComponent && (OutputIndex < 0 || OutputIndex >= outputs.Length))
        {
            throw Invalid(Title);
        }
        PropertyDriver? signal = null;
        if (UsesMusic)
        {
            if (MusicIndex > music.Length || InputMax <= InputMin || Attack < 0 || Release < 0)
            {
                throw Invalid(UiLanguage.Get("DriverInput"));
            }
            var selected = music[MusicIndex - 1];
            signal = new(Guid.NewGuid(), DriverOperation.Replace)
            {
                ControllerId = selected.ControllerId, Output = selected.Output,
                Mapping = new()
                {
                    InputMin = (double)InputMin, InputMax = (double)InputMax,
                    OutputMin = new((double)OutputMin), OutputMax = new((double)OutputMax),
                    Attack = (double)Attack / 1000, Release = (double)Release / 1000
                }
            };
        }
        if (schema != null)
        {
            var component = new ScriptComponent(componentId, schema.ScriptId);
            if (signal != null)
            {
                if (InputIndex < 0 || InputIndex >= inputs.Length)
                {
                    throw Invalid(Title);
                }
                component.Music.Add(inputs[InputIndex].Id, signal);
            }
            components.Add(component);
            signal = new(Guid.NewGuid(), DriverOperation.Replace)
            {
                ControllerId = component.Id, Output = outputs[OutputIndex].Id
            };
        }
        if (signal == null)
        {
            throw Invalid(UiLanguage.Get("MusicSources"));
        }
        var property = Properties[TargetIndex];
        if (!drivers.ContainsKey(property))
        {
            drivers[property] = [];
        }
        drivers[property].Add(signal with { Operation = operations[OperationIndex] });
    }

    private static InvalidOperationException Invalid(string dependency) =>
        new(UiLanguage.Format("LayerEffectInvalid", dependency));
}
