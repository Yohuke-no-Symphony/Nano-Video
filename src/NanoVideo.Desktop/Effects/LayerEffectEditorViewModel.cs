using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class LayerEffectEditorViewModel : ObservableObject, IDisposable
{
    public FrameRate FrameRate => file.Document.FrameRate;

    private readonly ProjectFile file;
    private readonly GraphAsset asset;
    private readonly Clip? source;
    private readonly DriverSource[] music;
    private readonly ComponentSchema[] available;
    private readonly IReadOnlyDictionary<Guid, ComponentSchema> schemas;
    private readonly ProjectAsset[] images;
    private readonly bool trusted;
    private readonly Dictionary<string, PropertyValue> edits = [];
    private readonly Guid sampleId = Guid.NewGuid();
    private bool ready;

    [ObservableProperty]
    private string name;

    [ObservableProperty]
    private bool associate;

    [ObservableProperty]
    private string status = "";

    [ObservableProperty]
    private string summary = "";

    [ObservableProperty]
    private LayerEffectValue[] values = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private LayerEffectPlan? plan;

    [ObservableProperty]
    private int connectionIndex;

    [ObservableProperty]
    private int imageIndex;

    public LayerEffectEditorViewModel(ProjectFile file, string name, ComponentSchema[] components, DriverSource[] music,
        Clip? source = null, double seconds = 0, bool trusted = false)
    {
        this.file = file;
        this.name = name;
        this.music = music;
        this.source = source;
        this.trusted = trusted;
        asset = EffectGraphs.Create(GraphKind.Filter, name);
        associate = source != null;
        schemas = components.ToDictionary(schema => schema.ScriptId);
        available = components.Where(schema => schema.Outputs.Any(port => port.Type is "Number" or "Vector2")).ToArray();
        ConnectionNames = [UiLanguage.Get("LayerEffectDirect"), .. available.Select(schema => schema.MenuPath)];
        connectionIndex = available.Length > 0 ? 1 : 0;
        var project = file.Document;
        images = project.Assets.Where(item => item.Kind == AssetKind.Image).ToArray();
        ImageNames = [UiLanguage.Get("LayerEffectShape"), .. images.Select(image => image.Name)];
        imageIndex = images.Length > 0 ? 1 : 0;
        previewTime = source == null ? Math.Max(0, seconds) :
            Math.Clamp(seconds, source.Start, Math.Max(source.Start, source.End - 1d / 1000));
        if (source != null)
        {
            foreach (var component in source.Components)
            {
                var label = project.Scripts.FirstOrDefault(script => script.Id == component.ScriptId)?.Label ??
                    component.ScriptId.ToString("N");
                var inputs = component.Music.Values.Select(driver => Signal(project, source, driver));
                var title = string.Join(" ← ", new[] { label }.Concat(inputs));
                Steps.Add(new(title, true, Refresh) { ComponentId = component.Id });
            }
            foreach (var (property, drivers) in source.Drivers.Where(pair => pair.Key != nameof(Clip.Volume)))
            {
                var title = $"{Channel(property)} ← {string.Join(" · ", drivers.Select(driver => Signal(project, source, driver)))}";
                Steps.Add(new(title, true, Refresh) { Driver = property });
            }
            foreach (var effect in source.Effects.Where(effect => effect.Stage != ComponentStage.Transition))
            {
                var title = effect.UsesGraph ? project.Graphs.FirstOrDefault(graph => graph.Id == effect.GraphId)?.Name :
                    effect.Material is { } material ? project.Resources.FirstOrDefault(item => item.Id == material.MaterialId)?.Name :
                    UiLanguage.Get(ComponentCatalog.Get(effect.Role).LabelId);
                if (title == null && VfxPresets.All.FirstOrDefault(graph => graph.Id == effect.GraphId) is { } preset)
                {
                    title = VfxPresets.Localize(preset).Name;
                }
                Steps.Add(new(title ?? UiLanguage.Get("Missing"), true, Refresh) { Effect = effect });
            }
            foreach (var curve in source.Curves.Where(item => item.Property != nameof(Clip.Volume)))
            {
                Steps.Add(new(UiLanguage.Format("LayerEffectAnimation", Channel(curve.Property), curve.Keys.Length),
                    false, Refresh) { Curve = curve.Property });
            }
        }
        else
        {
            foreach (var graph in project.Graphs.Where(graph => graph is { Kind: GraphKind.Filter, Definition: null } && graph.HasTimelineOutput))
            {
                Steps.Add(new(graph.Name, false, Refresh) { CanMove = true, Effect = new(Guid.NewGuid(), graph.Id) });
            }
            foreach (var material in project.Resources.Where(item => !item.Missing && item.Extension == ".nvmat"))
            {
                Steps.Add(new(material.Name, false, Refresh)
                {
                    CanMove = true, Effect = new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }
                });
            }
        }
        ready = true;
        Refresh();
    }

    public bool IsExtraction => source != null;
    public bool CanSave => Plan != null;
    public string Title => UiLanguage.Get(IsExtraction ? "LayerEffectExtract" : "LayerEffectCreate");
    public string Description => source == null ? UiLanguage.Get("LayerEffectComposeHint") :
        UiLanguage.Format("LayerEffectOrigin", source.Name, source.Start, source.End);
    public string[] ConnectionNames { get; }
    public string[] ImageNames { get; }
    public ObservableCollection<LayerEffectStep> Steps { get; } = [];
    public ObservableCollection<LayerEffectConnection> Connections { get; } = [];

    public void AddConnection()
    {
        if (ConnectionIndex >= 0 && ConnectionIndex < ConnectionNames.Length)
        {
            Connections.Add(new(ConnectionIndex == 0 ? null : available[ConnectionIndex - 1], music, Refresh));
            Refresh();
        }
    }

    public void RemoveConnection(LayerEffectConnection step)
    {
        if (Connections.Remove(step))
        {
            Refresh();
        }
    }

    public void MoveStep(LayerEffectStep step, int direction)
    {
        var from = Steps.IndexOf(step);
        var to = from + direction;
        if (source == null && from >= 0 && to >= 0 && to < Steps.Count)
        {
            Steps.Move(from, to);
            Refresh();
        }
    }

    partial void OnNameChanged(string value) => Refresh();
    partial void OnAssociateChanged(bool value) => Refresh();
    partial void OnImageIndexChanged(int value) => Refresh();

    private static string Channel(string name)
    {
        var label = UiLanguage.Get("Channel" + name);
        return label == "Channel" + name ? name : label;
    }

    private static string Signal(ProjectDocument project, Clip clip, PropertyDriver step)
    {
        if (step.ControllerId is not { } id)
        {
            return step.Source?.Property ?? step.Value.ToString();
        }
        var component = clip.Components.FirstOrDefault(item => item.Id == id);
        if (component != null)
        {
            return $"{project.Scripts.FirstOrDefault(item => item.Id == component.ScriptId)?.Label} / {step.Output}";
        }
        var controller = project.Sequence.Controllers.FirstOrDefault(item => item.Id == id);
        return $"{controller?.Name} / {UiLanguage.Get("Music" + step.Output)}";
    }
}
