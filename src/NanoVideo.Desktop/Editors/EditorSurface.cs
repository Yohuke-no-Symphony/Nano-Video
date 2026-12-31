using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
            available.TryGetValue(key, out var widget) && (control, widget.Kind) switch
            {
                (ScalarEditor, "NumericUpDown") or (ReorderList, "ListBox") => true,
                _ => control.GetType() == EditorTemplate.Create(widget.Kind).GetType()
            });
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
                var control = item.Kind == "ToolBar" ? template.ToolBar(item.Key) : template.Find(item.Key);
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
                    case ScalarEditor scalar:
                        var dragging = false;
                        scalar.DragStarted += () => dragging = true;
                        scalar.DragPreview += value => Send(new("preview", Number: value));
                        scalar.DragFinished += commit =>
                        {
                            dragging = false;
                            Send(new(commit ? "change" : "cancel", Number: scalar.Value));
                        };
                        scalar.PropertyChanged += (_, e) =>
                        {
                            if (!dragging && e.Property == ScalarEditor.ValueProperty)
                            {
                                Send(new("change", Number: scalar.Value));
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
                        AttachList(list, Send);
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
                    case Panel group when group is StackPanel or WrapPanel:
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
                    "NumericUpDown" or "ScalarEditor" or "CheckBox" or "ListBox" or "ReorderList" or "TreeView" => item with { Number = input.Number },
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
                        EditorTemplate.SetButtonLabel(button, widget.Text);
                        break;
                    case ScalarEditor scalar when scalar.Value != widget.Number:
                        scalar.Value = widget.Number;
                        break;
                    case NumericUpDown number when number.Value != (decimal)widget.Number:
                        number.Value = (decimal)widget.Number;
                        break;
                    case ListBox list:
                        UpdateList(list, widget);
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

    private void AttachList(ListBox list, Action<EditorWindowEvent> send)
    {
        void SendRow(int index, EditorWindowEvent input)
        {
            send((uint)index < list.ItemCount && list.Items[index] is EditorListRow row
                ? input with { RowIndex = index, RowKey = row.Key } : input);
        }

        list.DataTemplates.Add(new FuncDataTemplate<EditorListRow>((_, _) =>
        {
            var view = new EditorListRowView();
            view.Input += (row, input) =>
            {
                var index = list.Items.IndexOf(row);
                if (index >= 0)
                {
                    SendRow(index, input);
                }
            };
            return view;
        }, supportsRecycling: true));
        EditorListDrop.Attach(list,
            (row, _) => !disposed && list.Tag is string[] extensions &&
                extensions.Contains(row.Extension, StringComparer.OrdinalIgnoreCase),
            (row, index) => SendRow(index, new("drop", AssetId: row.Id) { ToIndex = index }));
        if (list is ReorderList sortable)
        {
            sortable.Reordered += (from, to) => SendRow(from, new("reorder") { FromIndex = from, ToIndex = to });
        }
        list.SelectionChanged += (_, _) => SendRow(list.SelectedIndex, new("change", Number: list.SelectedIndex));
    }

    private static void UpdateList(ListBox list, EditorWidget widget)
    {
        list.Tag = widget.DropExtensions;
        if (widget.Rows is { } rows)
        {
            if (list.ItemsSource is ObservableCollection<EditorListRow> current && current.Count == rows.Length)
            {
                for (var i = 0; i < rows.Length; i++)
                {
                    if (current[i] != rows[i])
                    {
                        current[i] = rows[i];
                    }
                }
            }
            else
            {
                list.ItemsSource = new ObservableCollection<EditorListRow>(rows);
            }
        }
        else if (list.ItemsSource is not string[] old || !old.SequenceEqual(widget.Items!))
        {
            list.ItemsSource = widget.Items;
        }
        list.SelectedIndex = (int)widget.Number;
    }

    private static void UpdateTree(TreeView tree, string[] items, int selected)
    {
        if (tree.Tag is not string[] old || !old.SequenceEqual(items))
        {
            var collapsed = new HashSet<string>();
            var pending = new Stack<(ItemsControl Parent, string Prefix)>();
            pending.Push((tree, ""));
            while (pending.TryPop(out var entry))
            {
                foreach (var child in entry.Parent.Items.OfType<TreeViewItem>())
                {
                    var path = entry.Prefix + child.Header;
                    if (!child.IsExpanded)
                    {
                        collapsed.Add(path);
                    }
                    pending.Push((child, path + "/"));
                }
            }
            tree.Items.Clear();
            tree.Tag = items;
            for (var i = 0; i < items.Length; i++)
            {
                ItemsControl parent = tree;
                var prefix = "";
                foreach (var part in items[i].Split('/'))
                {
                    var child = parent.Items.OfType<TreeViewItem>().FirstOrDefault(node => Equals(node.Header, part));
                    if (child is null)
                    {
                        child = new() { Header = part, IsExpanded = !collapsed.Contains(prefix + part) };
                        parent.Items.Add(child);
                    }
                    parent = child;
                    prefix += part + "/";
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
        foreach (var scalar in controls.Values.OfType<ScalarEditor>())
        {
            foreach (var handle in scalar.Children.OfType<NumericDragLabel>())
            {
                handle.CancelDrag();
            }
        }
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
