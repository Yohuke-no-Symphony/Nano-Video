using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Studio;
using VisualMusic.Media;

namespace VisualMusic.Desktop.Startup;

internal sealed partial class NewProjectViewModel : ObservableObject
{
    private readonly LibraryCatalog catalog;
    private readonly ProjectDocument current;
    private readonly ProjectFile? original;
    private ProjectFile? selectedTemplate;

    public NewProjectViewModel(StudioHost host, ProjectDocument document, ProjectFile? original, bool copy,
        LibraryEntry? preset = null)
    {
        current = document;
        this.original = original;
        Copy = copy;
        catalog = new(host.DirectoryPath);
        name = preset?.Name ?? (copy && original is not null ? document.Name + " 副本" : "未命名工程");
        parent = host.Settings.Workspace;
        linkAudio = host.Settings.LinkAudio;
        width = document.Width.ToString();
        height = document.Height.ToString();
        rate = FormatRate(document.FrameRate);
        Choices = [
            new("空白工程", "New", Blank: true),
            .. (copy ? [] : catalog.ListTemplates().Select(template =>
                new ProjectChoice(template.Name, template.BuiltIn ? "Layers" : "Folder", template)))
        ];
        selected = Choices.FirstOrDefault(item => item.Template == preset) ?? Choices[0];
        UpdatePreview();
    }

    public bool Copy { get; }
    public string Title => Copy ? "另存为独立工程" : "新建工程";
    public string SubmitText => Copy ? "保存副本" : "创建工程";
    public bool CanEditFormat => !Copy && Selected?.Template is null;
    public bool HasAudio => !string.IsNullOrWhiteSpace(Audio);
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool CanCreate => !Busy && !HasError && Selected is not null;
    public string InputSummary => TemplatePreview.Inputs(Selected, selectedTemplate);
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditFormat))]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    [NotifyPropertyChangedFor(nameof(InputSummary))]
    [NotifyPropertyChangedFor(nameof(PreviewSource))]
    private ProjectChoice? selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAudio))]
    private string? audio;

    [ObservableProperty]
    private bool linkAudio;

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

    partial void OnNameChanged(string value) => UpdatePreview();
    partial void OnParentChanged(string value) => UpdatePreview();
    partial void OnSelectedChanged(ProjectChoice? value)
    {
        selectedTemplate = null;
        FormatSummary = "";
        UpdatePreview();
    }
    partial void OnWidthChanged(string value) => UpdatePreview();
    partial void OnHeightChanged(string value) => UpdatePreview();
    partial void OnRateChanged(string value) => UpdatePreview();
    partial void OnAudioChanged(string? value) => UpdatePreview();

    private static string FormatRate(FrameRate frameRate) => frameRate.Denominator == 1
        ? frameRate.Numerator.ToString()
        : $"{frameRate.Numerator}/{frameRate.Denominator}";

    private (int Width, int Height, FrameRate Rate) ReadFormat()
    {
        if (!int.TryParse(Width, out var w) || w <= 0 || !int.TryParse(Height, out var h) || h <= 0)
        {
            throw new ArgumentException("画布宽高必须是正整数。");
        }
        var values = (Rate ?? "").Split('/');
        var denominator = 1;
        if (values.Length > 2 || !int.TryParse(values[0], out var numerator) || numerator <= 0 ||
            values.Length == 2 && (!int.TryParse(values[1], out denominator) || denominator <= 0))
        {
            throw new ArgumentException("帧率应为正整数或分数，例如 60 或 30000/1001。");
        }
        return (w, h, new(numerator, denominator));
    }

    private void UpdatePreview()
    {
        Target = "";
        Error = "";
        try
        {
            if (!CanEditFormat)
            {
                var format = Copy ? current : (selectedTemplate ??= catalog.OpenTemplate(Selected!.Template!)).Document;
                FormatSummary = $"{format.Width} × {format.Height}      {FormatRate(format.FrameRate)} fps";
            }
            if (string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(Parent))
            {
                throw new ArgumentException("请填写工程名称和父目录。");
            }
            Target = ProjectCreationService.Target(Parent, Name);
            if (CanEditFormat)
            {
                _ = ReadFormat();
            }
            if (Path.Exists(Path.GetDirectoryName(Target)))
            {
                throw new IOException("目标目录已存在，请修改工程名称或父目录。");
            }
            if (HasAudio && (!File.Exists(Audio) || AssetCatalog.Classify(Audio) != AssetKind.Audio))
            {
                throw new InvalidDataException("找不到主音轨，请选择可用的音频文件。");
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
            var directory = Parent;
            var master = !Copy && HasAudio ? Audio : null;
            var link = LinkAudio;
            var info = master is null ? null : await MediaProbe.ReadAsync(master);
            if (info is { HasAudio: false })
            {
                throw new InvalidDataException("所选主音轨不包含音频流。");
            }
            return await Task.Run(() => ProjectCreationService.Create(directory, document, source, master, link,
                info?.DurationSeconds));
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
