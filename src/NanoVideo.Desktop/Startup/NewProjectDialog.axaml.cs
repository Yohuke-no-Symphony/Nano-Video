using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using NanoVideo.Application.Library;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Startup;

public sealed partial class NewProjectDialog : Window
{
    private NewProjectViewModel Model => (NewProjectViewModel)DataContext!;
    private CancellationTokenSource? preview;

    public NewProjectDialog()
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        TemplateRegion.AddHandler(KeyDownEvent, OnTemplateKey, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            UiLanguage.Changed += Model.RefreshLabels;
            ProjectName.Focus();
            ProjectName.SelectAll();
            if (!Model.Copy && Model.Selected is { } choice)
            {
                BuildGroups();
                RevealChoice(choice);
                Model.PropertyChanged += OnModelChanged;
                _ = UpdateThumbnailAsync();
            }
        };
        Closed += (_, _) =>
        {
            UiLanguage.Changed -= Model.RefreshLabels;
            Model.PropertyChanged -= OnModelChanged;
            Model.CancelTemplateRead();
            ClearThumbnail();
        };
        Closing += (_, args) =>
        {
            if (Model.Busy)
            {
                args.Cancel = true;
            }
        };
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NewProjectViewModel.Selected) && Model.Selected is { } choice)
        {
            RevealChoice(choice);
        }
        else if (e.PropertyName == nameof(NewProjectViewModel.PreviewSource))
        {
            _ = UpdateThumbnailAsync();
        }
    }

    private readonly Dictionary<string, InspectorSection> sections = [];
    private readonly Dictionary<string, ListBox> lists = [];
    internal IReadOnlyDictionary<string, InspectorSection> Sections => sections;
    internal InspectorSection Section(string path) => sections[path];
    internal ListBox ChoiceList(string path) => path.Length == 0 ? Templates : lists[path];

    private void BuildGroups()
    {
        foreach (var group in Model.Templates.Children)
        {
            TemplateGroups.Children.Add(BuildSection(group));
        }
    }

    private InspectorSection BuildSection(ProjectTemplateGroup group)
    {
        var path = group.Path;
        var resource = "TemplateCategory." + path.Replace('/', '.');
        UiLabel title = UiLanguage.Packs[0].Strings.ContainsKey(resource)
            ? UiLanguage.Resource(resource) : path[(path.LastIndexOf('/') + 1)..];
        var section = (InspectorSection)((IDataTemplate)Resources["TemplateGroup"]!).Build(group)!;
        var body = (StackPanel)section.Body!;
        title.Bind(section, InspectorSection.TitleProperty);
        sections.Add(path, section);
        if (group.Choices.Length > 0)
        {
            var list = (ListBox)((IDataTemplate)Resources["TemplateList"]!).Build(group)!;
            list.DataContext = group;
            title.Bind(list, AutomationProperties.NameProperty);
            body.Children.Add(list);
            lists.Add(path, list);
        }
        foreach (var child in group.Children)
        {
            body.Children.Add(BuildSection(child));
        }
        return section;
    }

    private void OnChoiceSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ProjectChoice choice })
        {
            Model.Selected = choice;
        }
    }

    private void RevealChoice(ProjectChoice choice)
    {
        var path = choice.Category;
        for (var i = 0; i < path.Length;)
        {
            var slash = path.IndexOf('/', i);
            Section(slash < 0 ? path : path[..slash]).IsExpanded = true;
            i = slash < 0 ? path.Length : slash + 1;
        }
        var list = ChoiceList(path);
        foreach (var other in lists.Values.Prepend(Templates))
        {
            if (other != list)
            {
                other.SelectedItem = null;
            }
        }
        list.SelectedItem = choice;
        list.ScrollIntoView(choice);
        list.ContainerFromItem(choice)?.BringIntoView();
    }

    private IEnumerable<Control> Navigation(ProjectTemplateGroup group)
    {
        if (group.Path.Length > 0)
        {
            var section = Section(group.Path);
            yield return section.InspectorSectionToggle;
            if (!section.IsExpanded)
            {
                yield break;
            }
        }
        if (group.Choices.Length > 0)
        {
            yield return ChoiceList(group.Path);
        }
        foreach (var child in group.Children)
        {
            foreach (var row in Navigation(child))
            {
                yield return row;
            }
        }
    }

    private void OnTemplateKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down or Key.Left))
        {
            return;
        }
        var rows = Navigation(Model.Templates).ToArray();
        var index = Array.FindIndex(rows, row => row.IsKeyboardFocusWithin);
        if (index < 0)
        {
            return;
        }
        if (e.Key == Key.Left)
        {
            if (rows[index] is ListBox list && list != Templates)
            {
                var section = Section(((ProjectChoice)list.Items[0]!).Category);
                section.InspectorSectionToggle.Focus(NavigationMethod.Directional);
                section.IsExpanded = false;
                e.Handled = true;
            }
            return;
        }
        var down = e.Key == Key.Down;
        var next = index + (down ? 1 : -1);
        if (next < 0 || next >= rows.Length || rows[index] is ListBox current &&
            current.SelectedIndex != (down ? current.ItemCount - 1 : 0))
        {
            return;
        }
        if (rows[next] is ListBox target)
        {
            SelectAndFocus(target, down ? 0 : target.ItemCount - 1);
        }
        else
        {
            rows[next].Focus(NavigationMethod.Directional);
        }
        e.Handled = true;
    }

    private static void SelectAndFocus(ListBox list, int index)
    {
        list.SelectedIndex = index;
        list.ScrollIntoView(index);
        list.UpdateLayout();
        list.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
    }

    private void ClearThumbnail()
    {
        preview?.Cancel();
        preview?.Dispose();
        preview = null;
        var image = Thumbnail.Source as Bitmap;
        Thumbnail.Source = null;
        image?.Dispose();
        PreviewBox.IsVisible = false;
    }

    private async Task UpdateThumbnailAsync()
    {
        ClearThumbnail();
        if (Model.IsExample)
        {
            using var cover = NightVoyage.OpenCover();
            Thumbnail.Source = Bitmap.DecodeToWidth(cover, 384);
            RenderingPreview.IsVisible = false;
            PreviewBox.IsVisible = true;
            return;
        }
        if (Model.PreviewSource is not { } source)
        {
            return;
        }
        preview = new();
        var token = preview.Token;
        PreviewBox.IsVisible = true;
        RenderingPreview.IsVisible = true;
        try
        {
            var pixels = await Model.RenderThumbnailAsync(source, token);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(pixels);
            Thumbnail.Source = new Bitmap(stream);
            RenderingPreview.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
            if (!token.IsCancellationRequested)
            {
                PreviewBox.IsVisible = false;
            }
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                PreviewBox.IsVisible = false;
                System.Diagnostics.Trace.TraceWarning(UiLanguage.Get("TemplatePreviewError"), ex.Message);
            }
        }
    }

    internal NewProjectDialog(NewProjectViewModel model) : this()
    {
        DataContext = model;
        if (model.Copy)
        {
            MinWidth = 500;
            MinHeight = 280;
            Width = 585;
            Height = 340;
        }
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (await PickFolder(this) is { } directory)
        {
            Model.Parent = directory;
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private async void OnSubmit(object? sender, RoutedEventArgs e)
    {
        if (await Model.CreateAsync() is { } file)
        {
            Close(file);
        }
    }
}
