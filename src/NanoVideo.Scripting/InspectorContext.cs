using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>Read-only inputs and change proposals for a custom inspector. Desktop controls, project objects and history stay outside its scope.</summary>
public sealed class InspectorContext
{
    private readonly InspectorRequest request;
    private readonly List<InspectorControl> controls = [];
    private readonly Dictionary<string, InspectorValue> changes = [];
    private bool activated;

    private readonly List<EditorAction> editorActions = [];

    internal InspectorContext(InspectorRequest request, AssetReader assets)
    {
        this.request = request;
        AssetDatabase = assets;
        Editor = new(action =>
        {
            if (!activated || !action.ValidFor(assets))
            {
                throw new InvalidOperationException(nameof(Button));
            }
            editorActions.Add(action);
        });
    }

    public AssetReader AssetDatabase { get; }
    public EditorCommands Editor { get; }

    public Guid InstanceId => request.Inputs.InstanceId;
    public Guid OwnerId => request.Inputs.ObjectId;
    public string? Property => request.Field;
    public IEnumerable<string> Keys => request.Values.Keys.Where(Allowed);

    public InspectorValue Read(string key) => Allowed(key) && request.Values.TryGetValue(key, out var value)
        ? value : throw new ArgumentException(nameof(key));

    public void Field(string key, string? label = null, string? group = null, bool readOnly = false,
        string? horizontalGroup = null)
    {
        _ = Read(key);
        controls.Add(new(key, label, group, readOnly, HorizontalGroup: horizontalGroup));
    }

    public void Default(string? label = null)
    {
        if (Property is { } key)
        {
            Field(key, label);
            return;
        }
        foreach (var id in Keys)
        {
            Field(id);
        }
    }

    public bool Button(string id, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        controls.Add(new(id, label, IsButton: true));
        var clicked = request.Action == id;
        activated |= clicked;
        return clicked;
    }

    public void Set(string key, InspectorValue value)
    {
        _ = Read(key);
        if (!activated)
        {
            throw new InvalidOperationException(nameof(Button));
        }
        changes[key] = value;
    }

    public void Set(string key, double value) => Set(key, new InspectorValue(Number: value));
    public void Set(string key, Vector2 value) => Set(key, new InspectorValue(Number: new(value)));
    public void Set(string key, Vector3 value) => Set(key, new InspectorValue(Number: new(value)));
    public void Set(string key, bool value) => Set(key, new InspectorValue(Literal: new("Boolean", value ? "true" : "false")));
    public void Set(string key, string value) => Set(key, new InspectorValue(Literal: new(Read(key).Literal!.Type, value)));

    public Guid GetReference(string key) => Read(key).Reference ?? throw new ArgumentException(nameof(key));
    public void SetReference(string key, Guid id) => Set(key, new InspectorValue(Reference: id));
    public void ClearReference(string key) => SetReference(key, Guid.Empty);

    internal InspectorPresentation Result() => new([.. controls], changes)
    {
        EditorActions = [.. editorActions]
    };

    private bool Allowed(string key) => request.Field is null || request.Field == key ||
        key.StartsWith(request.Field + "/", StringComparison.Ordinal);
}
