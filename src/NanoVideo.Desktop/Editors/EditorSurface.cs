using Avalonia;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;
using Avalonia.Controls.Primitives;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Editors;

// Reuse controls while their structure remains stable so edits keep the caret, scroll position and pointer capture.
internal sealed class EditorSurface : IDisposable
{
    private readonly Dictionary<string, Control> controls = new(StringComparer.Ordinal);
    private readonly EditorTemplate template;
    private readonly List<(string Key, string Kind, string? Parent)> structure = [];
    private bool writing;
    private bool disposed;

    public EditorSurface(ProjectResource[] resources, EditorWindowSchema schema, EditorWidget[] widgets, Action<EditorWindowEvent> input)
    {
        template = new(resources);
        var fallback = WorkbenchTemplates.EditorFallback();
        var body = (StackPanel)fallback.Content!;
        var root = schema.View is { } source ? template.Load(schema.Path, source) : null;
        var available = Flatten(widgets).ToDictionary(item => item.Key);
        template.Validate(_ => false, (key, control) =>
            available.TryGetValue(key, out var widget) && control.GetType() == EditorTemplate.Create(widget.Kind).GetType());
        Populate(body, widgets, null);
        if (root is null || body.Children.Count > 0)
        {
            if (root is not null)
            {
                body.Children.Insert(0, root);
            }
            Root = fallback;
        }
        else
        {
            Root = root;
        }

        void Populate(Panel parent, IEnumerable<EditorWidget> entries, string? owner)
        {
            foreach (var item in entries)
            {
                structure.Add((item.Key, item.Kind, owner));
                var control = template.Find(item.Key);
                if (control is null)
                {
                    control = EditorTemplate.Create(item.Kind);
                    control.Name = item.Key;
                    parent.Children.Add(control);
                }
                controls.Add(item.Key, control);
                void Send(EditorWindowEvent e)
                {
                    if (!writing && !disposed)
                    {
                        input(e with { Target = item.Key });
                    }
                }
                switch (control)
                {
                    case Button button when button is not CheckBox:
                        button.Click += (_, _) => Send(new("click"));
                        break;
                    case TextBox text:
                        text.PropertyChanged += (_, e) =>
                        {
                            if (e.Property == TextBox.TextProperty)
                            {
                                Send(new("change", Text: text.Text ?? ""));
                            }
                        };
                        break;
                    case NumericUpDown number:
                        number.ValueChanged += (_, _) =>
                        {
                            if (number.Value is { } value)
                            {
                                Send(new("change", Number: (double)value));
                            }
                        };
                        break;
                    case CheckBox toggle:
                        toggle.IsCheckedChanged += (_, _) => Send(new("change", Number: toggle.IsChecked == true ? 1 : 0));
                        break;
                    case VectorEditor vector:
                        vector.PreviewCommand = new RelayCommand<Point>(point => Send(new("preview", X: point.X, Y: point.Y)));
                        vector.CommitCommand = new RelayCommand<Point>(point => Send(new("change", X: point.X, Y: point.Y)));
                        vector.CancelCommand = new RelayCommand(() => Send(new("cancel")));
                        break;
                    case EditorDrawingSurface drawing:
                        drawing.Input = Send;
                        break;
                    case ListBox list:
                        list.SelectionChanged += (_, _) => Send(new("change", Number: list.SelectedIndex));
                        break;
                    case TreeView tree:
                        tree.SelectionChanged += (_, _) =>
                        {
                            if (tree.SelectedItem is TreeViewItem { Tag: int index })
                            {
                                Send(new("change", Number: index));
                            }
                        };
                        break;
                    case StackPanel group:
                        Populate(group, item.Children ?? [], item.Key);
                        break;
                }
            }
        }
    }

    public Control Root { get; }
    internal bool MatchesViews(ProjectResource[] resources) => template.Matches(resources);
    public bool Matches(ProjectResource[] resources, EditorWidget[] widgets) =>
        template.Matches(resources) && structure.SequenceEqual(Structure(widgets, null));

    private static IEnumerable<(string, string, string?)> Structure(IEnumerable<EditorWidget> widgets, string? owner)
    {
        foreach (var item in widgets)
        {
            yield return (item.Key, item.Kind, owner);
            if (item.Children is { } children)
            {
                foreach (var child in Structure(children, item.Key))
                {
                    yield return child;
                }
            }
        }
    }

    private static IEnumerable<EditorWidget> Flatten(IEnumerable<EditorWidget> widgets) =>
        widgets.SelectMany(widget => widget.Children is null ? [widget] : Flatten(widget.Children).Prepend(widget));

    public void Present(EditorWidget[] widgets, AssetReader? reader, IReadOnlyDictionary<string, EditorWindowEvent>? drafts = null)
    {
        writing = true;
        try
        {
            foreach (var item in Flatten(widgets))
            {
                // A worker response may predate several local edits. Keep the most recent draft even when rebuilding the layout.
                var widget = drafts?.GetValueOrDefault(item.Key) is { } input ? item.Kind switch
                {
                    "TextBox" => item with { Text = input.Text },
                    "VectorEditor" => item with { Number = input.X, Second = input.Y },
                    "NumericUpDown" or "CheckBox" or "ListBox" or "TreeView" => item with { Number = input.Number },
                    _ => item
                } : item;
                switch (controls[widget.Key])
                {
                    case TextBox text when text.Text != widget.Text:
                        text.Text = widget.Text;
                        break;
                    case TextBlock label:
                        label.Text = widget.Text;
                        break;
                    case CheckBox toggle:
                        toggle.Content = widget.Text;
                        toggle.IsChecked = widget.Number != 0;
                        break;
                    case Button button:
                        button.Content = widget.Text;
                        break;
                    case NumericUpDown number when number.Value != (decimal)widget.Number:
                        number.Value = (decimal)widget.Number;
                        break;
                    case ListBox list:
                        if (list.ItemsSource is not string[] old || !old.SequenceEqual(widget.Items!))
                        {
                            list.ItemsSource = widget.Items;
                        }
                        list.SelectedIndex = (int)widget.Number;
                        break;
                    case TreeView tree:
                        UpdateTree(tree, widget.Items!, (int)widget.Number);
                        break;
                    case VectorEditor vector:
                        vector.X = widget.Number;
                        vector.Y = widget.Second;
                        break;
                    case EditorDrawingSurface canvas:
                        canvas.Present(widget, reader);
                        break;
                }
            }
        }
        finally
        {
            writing = false;
        }
    }

    private static void UpdateTree(TreeView tree, string[] items, int selected)
    {
        if (tree.Tag is not string[] old || !old.SequenceEqual(items))
        {
            tree.Items.Clear();
            tree.Tag = items;
            for (var i = 0; i < items.Length; i++)
            {
                ItemsControl parent = tree;
                foreach (var part in items[i].Split('/'))
                {
                    var child = parent.Items.OfType<TreeViewItem>().FirstOrDefault(node => Equals(node.Header, part));
                    if (child is null)
                    {
                        child = new() { Header = part, IsExpanded = true };
                        parent.Items.Add(child);
                    }
                    parent = child;
                }
                parent.Tag = i;
            }
        }
        tree.SelectedItem = Find(tree);

        TreeViewItem? Find(ItemsControl parent)
        {
            foreach (var item in parent.Items.OfType<TreeViewItem>())
            {
                if (Equals(item.Tag, selected))
                {
                    return item;
                }
                if (Find(item) is { } found)
                {
                    return found;
                }
            }
            return null;
        }
    }

    internal void CancelCapture()
    {
        foreach (var label in controls.Values.OfType<VectorEditor>().SelectMany(vector => vector.Labels))
        {
            label.CancelDrag();
        }
        foreach (var canvas in controls.Values.OfType<EditorDrawingSurface>())
        {
            canvas.Cancel();
        }
    }

    public void Dispose()
    {
        disposed = true;
        foreach (var canvas in controls.Values.OfType<EditorDrawingSurface>())
        {
            canvas.Dispose();
        }
    }
}
