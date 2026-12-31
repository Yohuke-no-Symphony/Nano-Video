using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

public sealed class EditorWindowContext
{
    private readonly List<EditorWidget> widgets = [];
    private readonly HashSet<string> keys = new(StringComparer.Ordinal);
    private List<EditorWidget> parent;
    private bool repaint;
    private bool close;
    private bool preview;
    private string? open;
    private bool create;
    private Guid? openAsset;

    internal EditorWindowContext(EditorWindowRequest request, EditorSnapshot snapshot, EditorSelection selection)
    {
        InstanceId = request.InstanceId;
        AssetId = request.AssetId;
        Event = request.Event;
        Snapshot = snapshot;
        Selection = selection;
        parent = widgets;
    }

    public EditorSnapshot Snapshot { get; }
    public EditorSelection Selection { get; }
    public Guid InstanceId { get; }
    public Guid? AssetId { get; }
    public EditorWindowEvent Event { get; }
    internal EditorChangeSet? Changes { get; private set; }

    public void Repaint() => repaint = true;
    public void Close() => close = true;

    public void Open(string id, Guid? assetId = null, bool newInstance = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        open = id;
        openAsset = assetId;
        create = newInstance;
    }

    public void GetWindow<T>(Guid? assetId = null) where T : EditorWindow => Open(typeof(T).FullName!, assetId);
    public void CreateWindow<T>(Guid? assetId = null) where T : EditorWindow => Open(typeof(T).FullName!, assetId, true);
    public void Apply(EditorChangeSet changes) => Propose(changes, false);
    public void Preview(EditorChangeSet changes) => Propose(changes, true);
    public void Label(string key, string text) => Add(new("TextBlock", key, text));

    public bool Button(string key, string label)
    {
        Add(new("Button", key, label));
        return Event is { Kind: "click" } && Event.Target == key;
    }

    public string Text(string key, string value)
    {
        var current = Changed(key) ? Event.Text : value;
        Add(new("TextBox", key, current));
        return current;
    }

    public double Number(string key, double value)
    {
        var current = Event.Target == key && Event.Kind is "change" or "preview" ? Event.Number : value;
        Add(new("NumericUpDown", key, Number: current));
        return current;
    }

    public double Scalar(string key, double value)
    {
        var current = Event.Target == key && Event.Kind is "change" or "preview" ? Event.Number : value;
        Add(new("ScalarEditor", key, Number: current));
        return current;
    }

    public (double X, double Y) Vector(string key, double x, double y)
    {
        var value = Event.Target == key && Event.Kind is "change" or "preview" ? (Event.X, Event.Y) : (x, y);
        Add(new("VectorEditor", key, Number: value.Item1, Second: value.Item2));
        return value;
    }

    public bool Toggle(string key, string label, bool value)
    {
        var current = Changed(key) ? Event.Number != 0 : value;
        Add(new("CheckBox", key, label, current ? 1 : 0));
        return current;
    }

    public int List(string key, IEnumerable<string> items, int selected = -1, string[]? dropExtensions = null) =>
        Items("ListBox", key, items, selected, dropExtensions);
    public int ReorderList(string key, IEnumerable<string> items, int selected = -1, string[]? dropExtensions = null) =>
        Items("ReorderList", key, items, selected, dropExtensions);
    public int ListRows(string key, IEnumerable<EditorListRow> rows, int selected = -1, string[]? dropExtensions = null) =>
        Rows("ListBox", key, rows, selected, dropExtensions);
    public int ReorderRows(string key, IEnumerable<EditorListRow> rows, int selected = -1, string[]? dropExtensions = null) =>
        Rows("ReorderList", key, rows, selected, dropExtensions);
    public int Tree(string key, IEnumerable<string> paths, int selected = -1) => Items("TreeView", key, paths, selected);
    public void Row(string key, Action content) => Group("Row", key, content);
    public void ToolBar(string key, Action content) => Group("ToolBar", key, content);
    public void Column(string key, Action content) => Group("Column", key, content);

    public EditorCanvas Canvas(string key, double height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        List<EditorDrawing> drawing = [];
        Add(new("Canvas", key, Number: height, Drawing: drawing));
        return new(drawing, key == Event.Target ? Event : new(), height);
    }

    internal EditorWindowFrame Result(string? state, string? localState) =>
        new(InstanceId, [.. widgets], state, repaint, close, open, create, openAsset, preview, localState);

    private void Propose(EditorChangeSet changes, bool isPreview)
    {
        if (Changes is not null || !changes.IsValidFor(Snapshot))
        {
            throw new InvalidOperationException(nameof(EditorChangeSet));
        }
        preview = isPreview;
        Changes = changes;
    }

    private bool Changed(string key) => Event.Kind == "change" && Event.Target == key;

    private int Items(string kind, string key, IEnumerable<string> items, int selected, string[]? dropExtensions = null)
        => ListWidget(new(kind, key, Items: [.. items]), selected, dropExtensions);

    private int Rows(string kind, string key, IEnumerable<EditorListRow> rows, int selected, string[]? dropExtensions)
    {
        var snapshot = rows.ToArray();
        var rowKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in snapshot)
        {
            ArgumentNullException.ThrowIfNull(row);
            ArgumentException.ThrowIfNullOrWhiteSpace(row.Key);
            if (!rowKeys.Add(row.Key))
            {
                throw new ArgumentException($"{key}/{row.Key}", nameof(rows));
            }
        }
        return ListWidget(new(kind, key) { Rows = snapshot }, selected, dropExtensions);
    }

    private int ListWidget(EditorWidget widget, int selected, string[]? dropExtensions)
    {
        var current = selected;
        if (Changed(widget.Key))
        {
            current = widget.Rows is { } rows && Event.RowKey is { } key
                ? Array.FindIndex(rows, row => row.Key == key) : (int)Event.Number;
        }
        Add(widget with
        {
            Number = current,
            DropExtensions = dropExtensions?.Where(extension => !string.IsNullOrWhiteSpace(extension))
                .Select(extension => "." + extension.Trim().TrimStart('.')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        });
        return current;
    }

    private void Group(string kind, string key, Action content)
    {
        List<EditorWidget> children = [];
        Add(new(kind, key, Children: children));
        var previous = parent;
        parent = children;
        try
        {
            content();
        }
        finally
        {
            parent = previous;
        }
    }

    private void Add(EditorWidget widget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(widget.Key);
        if (!keys.Add(widget.Key))
        {
            throw new ArgumentException(widget.Key);
        }
        parent.Add(widget);
    }
}
