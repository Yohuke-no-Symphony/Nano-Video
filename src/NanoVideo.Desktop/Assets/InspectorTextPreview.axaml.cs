using System.Text;
using Avalonia.Controls;
using AvaloniaEdit.Highlighting;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.CodeEditing;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class InspectorTextPreview : UserControl
{
    private const int PREVIEW_CHARS = 64 * 1024;
    private CancellationTokenSource? pending;
    private bool loaded;

    internal static bool Supports(ProjectResource file) =>
        file.IsTextAsset || HighlightingManager.Instance.GetDefinitionByExtension(file.Extension) is not null;

    internal InspectorTextPreview(string source, string extension)
    {
        InitializeComponent();
        WorkbenchTheme.Watch(this, () => CodeUi.Refresh(Source));
        Source.ShowLineNumbers = extension is not (".txt" or ".md");
        Source.WordWrap = !Source.ShowLineNumbers;
        Source.Options.EnableHyperlinks = false;
        Source.Options.EnableEmailHyperlinks = false;
        Source.Options.LineHeightFactor = 1.3;
        var transformers = Source.TextArea.TextView.LineTransformers;
        if (extension is ".hlsl" or ".hlsli")
        {
            transformers.Add(new CodeColorizer { IsShader = true });
        }
        else
        {
            var syntax = extension switch
            {
                ".asmdef" or ".asmref" => ".json",
                ".axaml" => ".xml",
                _ => extension
            };
            if (HighlightingManager.Instance.GetDefinitionByExtension(syntax) is { } language)
            {
                transformers.Add(new PreviewColorizer(language));
            }
        }
        Display(source);
    }

    internal InspectorTextPreview(ProjectFile file, ProjectResource resource) : this("", resource.Extension)
    {
        var path = resource.FrozenPath ?? AssetDisk.Resolve(file.DirectoryPath, resource.Path);
        _ = new InspectorVisibility(this, visible =>
        {
            if (!visible)
            {
                pending?.Cancel();
            }
            else if (!loaded && (pending is null || pending.IsCancellationRequested))
            {
                _ = LoadAsync(path);
            }
        });
    }

    private async Task LoadAsync(string path)
    {
        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            var text = await Task.Run(async () =>
            {
                using var reader = new StreamReader(path, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
                var buffer = new char[PREVIEW_CHARS + 1];
                var count = await reader.ReadBlockAsync(buffer, request.Token);
                return new string(buffer, 0, count);
            }, request.Token);
            if (!request.IsCancellationRequested)
            {
                loaded = true;
                Display(text);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!request.IsCancellationRequested)
            {
                loaded = true;
                Content = new InspectorNotice(ex.Message);
            }
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
            }
        }
    }

    private void Display(string text)
    {
        Truncated.IsVisible = text.Length > PREVIEW_CHARS;
        var count = Math.Min(text.Length, PREVIEW_CHARS);
        if (Truncated.IsVisible && char.IsHighSurrogate(text[count - 1]))
        {
            count--;
        }
        Source.Text = text[..count];
    }
}
