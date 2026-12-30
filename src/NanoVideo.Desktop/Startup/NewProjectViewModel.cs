using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

internal sealed partial class NewProjectViewModel : ObservableObject
{
    private readonly LibraryCatalog catalog;
    private readonly ProjectDocument current;
    private readonly ProjectFile? original;
    private readonly StudioTaskScope operations;
    private ProjectFile? selectedTemplate;
    private CancellationTokenSource? templateRead;
    private Task templateLoad = Task.CompletedTask;
    private string templateError = "";
    private string? suggestedName;

    public NewProjectViewModel(StudioHost host, ProjectDocument document, ProjectFile? original, bool copy,
        LibraryEntry? preset = null, StudioTaskScope? operations = null)
    {
        current = document;
        this.original = original;
        this.operations = operations ?? new(host.Tasks, () => Name);
        Copy = copy;
        catalog = new(host.DirectoryPath);
        name = preset?.Name ?? (copy && original is not null
            ? UiLanguage.Format("ProjectCopyName", document.Name)
            : UiLanguage.Get("UntitledProject"));
        parent = host.Settings.Workspace;
        width = document.Width.ToString();
        height = document.Height.ToString();
        rate = VideoFormats.FormatRate(document.FrameRate);
        Choices = [
            new("", "New", blank: true),
            .. (copy ? Array.Empty<ProjectChoice>() : [new ProjectChoice(NightVoyage.Name, "Star", example: true)]),
            .. (copy ? [] : catalog.ListTemplates().Select(template =>
                new ProjectChoice(template.Name, template.BuiltIn ? "Layers" : "Folder", template)))
        ];
        Templates = new(Choices);
        Selected = Choices.FirstOrDefault(item => item.Template == preset) ?? Choices[0];
    }

    public bool Copy { get; }
    public string Title => UiLanguage.Get(Copy ? "SaveProjectCopyTitle" : "NewProjectTitle");
    public string SubmitText => UiLanguage.Get(Copy ? "SaveProjectCopy" : "CreateProject");
    public bool CanEditFormat => !Copy && Selected?.Blank == true;
    public bool IsExample => Selected?.Example == true;
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool CanCreate => !Busy && !HasError && Selected is not null;
    public string InputSummary => IsExample ? UiLanguage.Get("NightSummary") : TemplatePreview.Inputs(Selected, selectedTemplate);
    public bool ShowPreviewDetails => !Copy && Selected is { Blank: false };
    public string TemplateHint => Selected?.Template is { TemplateHint: { } hint } entry
        ? entry.BuiltIn ? UiLanguage.Get(hint) : hint
        : "";
    public bool HasTemplateHint => TemplateHint.Length > 0;
    private int PreviewSeconds => Selected?.Template?.PreviewSeconds ?? LibraryEntry.DEFAULT_PREVIEW_SECONDS;
    public string PreviewCaption => IsExample ? UiLanguage.Get("NightCover") : UiLanguage.Format("TemplatePreviewTime", PreviewSeconds);
    public string PreviewTip => IsExample ? UiLanguage.Get("NightCover") : UiLanguage.Format("TemplatePreviewTip", PreviewSeconds);
    public ProjectFile? PreviewSource => Copy ? null : TemplatePreview.Source(Selected, selectedTemplate);

    [ObservableProperty]
    private string name;

    [ObservableProperty]
    private string parent;

    [ObservableProperty]
    private string width;

    [ObservableProperty]
    private string height;

    [ObservableProperty]
    private string rate;

    public ProjectChoice[] Choices { get; }
    public ProjectTemplateGroup Templates { get; }
    public ProjectChoice[] GeneralChoices => Templates.Choices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditFormat))]
    [NotifyPropertyChangedFor(nameof(IsExample))]
    [NotifyPropertyChangedFor(nameof(ShowPreviewDetails))]
    [NotifyPropertyChangedFor(nameof(TemplateHint))]
    [NotifyPropertyChangedFor(nameof(HasTemplateHint))]
    [NotifyPropertyChangedFor(nameof(PreviewCaption))]
    [NotifyPropertyChangedFor(nameof(PreviewTip))]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    [NotifyPropertyChangedFor(nameof(InputSummary))]
    [NotifyPropertyChangedFor(nameof(PreviewSource))]
    private ProjectChoice? selected;

    [ObservableProperty]
    private bool includeCode;

    [ObservableProperty]
    private string target = "";

    [ObservableProperty]
    private string formatSummary = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private string error = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private bool busy;

    public void RefreshLabels()
    {
        foreach (var choice in Choices)
        {
            choice.RefreshLabels();
        }
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SubmitText));
        OnPropertyChanged(nameof(InputSummary));
        OnPropertyChanged(nameof(PreviewCaption));
        OnPropertyChanged(nameof(PreviewTip));
        OnPropertyChanged(nameof(TemplateHint));
        if (!Busy && Selected?.Template is { BuiltIn: true })
        {
            OnSelectedChanged(Selected);
            OnPropertyChanged(nameof(PreviewSource));
        }
        else if (!Busy)
        {
            UpdatePreview();
        }
    }

    partial void OnNameChanged(string value)
    {
        if (value != suggestedName)
        {
            suggestedName = null;
        }
        UpdatePreview();
    }
    partial void OnParentChanged(string value) => UpdatePreview();
    partial void OnSelectedChanged(ProjectChoice? value)
    {
        CancelTemplateRead();
        selectedTemplate = null;
        templateError = "";
        FormatSummary = "";
        if (value?.Example == true && Name == UiLanguage.Get("UntitledProject"))
        {
            var suggested = NightVoyage.Name;
            if (!string.IsNullOrWhiteSpace(Parent))
            {
                for (var i = 2; Path.Exists(Path.Combine(Parent, suggested)); i++)
                {
                    suggested = $"{NightVoyage.Name} {i}";
                }
            }
            suggestedName = Name = suggested;
        }
        else if (value?.Example != true && suggestedName is not null)
        {
            Name = UiLanguage.Get("UntitledProject");
        }
        templateLoad = value?.Template is { } entry ? LoadTemplateAsync(entry) : Task.CompletedTask;
        UpdatePreview();
    }
    partial void OnWidthChanged(string value) => UpdatePreview();
    partial void OnHeightChanged(string value) => UpdatePreview();
    partial void OnRateChanged(string value) => UpdatePreview();

    public void CancelTemplateRead() => templateRead?.Cancel();

    private async Task LoadTemplateAsync(LibraryEntry entry)
    {
        using var pending = new CancellationTokenSource();
        templateRead = pending;
        try
        {
            var loaded = await operations.RunAsync("Tasks.LoadTemplate", async context =>
            {
                context.ReportProgress(new(Detail: entry.Name));
                var template = await Task.Run(() => catalog.OpenTemplate(entry), context.CancellationToken);
                context.CancellationToken.ThrowIfCancellationRequested();
                return template;
            }, restrictEditing: false, canCancel: true, keepHistory: false, resource: entry.Path,
                cancellationToken: pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            selectedTemplate = loaded;
        }
        catch (Exception) when (pending.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            templateError = ex is OperationCanceledException ? UiLanguage.Get("Tasks.Cancelled") : ex.Message;
        }
        finally
        {
            if (ReferenceEquals(templateRead, pending))
            {
                templateRead = null;
            }
        }
        UpdatePreview();
        OnPropertyChanged(nameof(InputSummary));
        OnPropertyChanged(nameof(PreviewSource));
    }

    public Task<byte[]> RenderThumbnailAsync(ProjectFile source, CancellationToken token)
    {
        var seconds = PreviewSeconds;
        return operations.RunAsync("Tasks.TemplatePreview", context =>
            Task.Run(() => TemplatePreview.RenderAsync(source, context.CancellationToken, seconds), context.CancellationToken),
            restrictEditing: false, canCancel: true, keepHistory: false, resource: source.Path, cancellationToken: token);
    }

    private (int Width, int Height, FrameRate Rate) ReadFormat()
    {
        if (!int.TryParse(Width, out var w) || w <= 0 || !int.TryParse(Height, out var h) || h <= 0)
        {
            throw new ArgumentException(UiLanguage.Get("InvalidCanvasSize"));
        }
        if (!VideoFormats.TryParseRate(Rate, out var parsedRate))
        {
            throw new ArgumentException(UiLanguage.Get("InvalidFrameRate"));
        }
        return (w, h, parsedRate);
    }

    private void UpdatePreview()
    {
        Target = "";
        Error = templateError;
        if (HasError)
        {
            return;
        }
        try
        {
            if (IsExample)
            {
                FormatSummary = UiLanguage.Format("NightFormat", NightVoyage.WIDTH, NightVoyage.HEIGHT,
                    VideoFormats.FormatRate(NightVoyage.FrameRate), NightVoyage.DURATION);
            }
            else if ((Copy ? current : selectedTemplate?.Document) is { } format)
            {
                FormatSummary = $"{format.Width} × {format.Height}      {VideoFormats.FormatRate(format.FrameRate)} fps";
            }
            if (string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(Parent))
            {
                throw new ArgumentException(UiLanguage.Get("ProjectLocationRequired"));
            }
            Target = ProjectCreationService.Target(Parent, Name);
            if (CanEditFormat)
            {
                _ = ReadFormat();
            }
            if (Path.Exists(Path.GetDirectoryName(Target)))
            {
                throw new IOException(UiLanguage.Get("ProjectFolderExists"));
            }
        }
        catch (Exception error)
        {
            Error = error.Message;
        }
    }

    public async Task<ProjectFile?> CreateAsync()
    {
        if (Busy || Selected is null)
        {
            return null;
        }
        UpdatePreview();
        if (HasError)
        {
            return null;
        }

        Busy = true;
        try
        {
            await templateLoad;
            if (HasError || Selected?.Template is not null && selectedTemplate is null)
            {
                return null;
            }
            var directory = Parent;
            if (IsExample)
            {
                var title = Name;
                var advanced = IncludeCode;
                return await operations.RunAsync("Tasks.CreateProject", context =>
                {
                    context.ReportProgress(new(Detail: title));
                    return Task.Run(() => NightVoyage.CreateAsync(directory, title, advanced, context.CancellationToken),
                        context.CancellationToken);
                }, canCancel: true, resource: Target);
            }
            var source = Copy ? original : selectedTemplate;
            ProjectDocument document;
            if (Copy || source is not null)
            {
                document = (Copy ? current : source!.Document) with { Name = Name };
            }
            else
            {
                var format = ReadFormat();
                document = new(Name, format.Width, format.Height, format.Rate);
            }
            return await operations.RunAsync(Copy ? "Tasks.SaveProjectCopy" : "Tasks.CreateProject", context =>
            {
                context.ReportProgress(new(Detail: document.Name));
                context.EnterCommit();
                return Task.Run(() => ProjectCreationService.Create(directory, document, source));
            }, resource: Target);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception error)
        {
            Error = error.Message;
            return null;
        }
        finally
        {
            Busy = false;
        }
    }
}
