using Avalonia.Controls;
using Avalonia.VisualTree;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private GraphAsset[] MaterialShaderGraphs(MaterialAsset asset) => asset.Passes.Length == 0
        ? Document.Graphs.Where(g => g.Kind == GraphKind.Shader && g.HasTimelineOutput).ToArray() : [];

    private InspectorRow MaterialShaderRow(ProjectResource resource, MaterialAsset asset,
        bool instance = false, bool locked = false, int? pass = null)
    {
        var document = Document;
        var file = File;
        var row = assets.Model.Find(asset.Id);
        var field = pass.HasValue ? $"PassShader.{pass}" : nameof(MaterialAsset.ShaderId);
        var reference = DescribeReference(document, asset.Id, field) with { Locked = locked || row is { ReadOnly: true } };
        var choices = document.Scripts.Where(s => s.Kind == "Shader" && !s.Missing)
            .Select(s => (Id: (Guid?)s.Id, Name: s.Path ?? s.Label)).ToList();
        if (pass.HasValue)
        {
            choices.Insert(0, (null, UiLanguage.Get("MaterialAutomatic")));
        }
        else
        {
            choices.AddRange(MaterialShaderGraphs(asset).Select(g => ((Guid?)g.Id, g.Name)));
        }
        var picker = ReferencePicker(reference, [.. choices], reference.IsInherited ? null : reference.AssetId,
            pass.HasValue ? "MaterialPassShader" : "MaterialShader", thumbnail: false);
        var title = UiLanguage.Resource("MaterialChooseShader", resource.Name, row?.References ?? 0);
        picker.EnablePreview(Describe, () => ReferenceEquals(document, Document) && file?.Path == File?.Path &&
            picker.IsAttachedToVisualTree(), Choose);
        return new(instance ? UiLanguage.Resource("MaterialSharedShader") : "Shader", picker, title);

        async Task<AssetChoice?> Choose(Window owner, AssetChoice[] options, int index)
        {
            using var model = new ShaderSelectionViewModel(options, index, resource.Name, row?.References ?? 0,
                Preview, Inspect);
            return await new ShaderSelectionWindow(model).ShowDialog<AssetChoice?>(owner);
        }

        Task<ShaderParameterPreview[]> Inspect(AssetChoice choice, CancellationToken token)
        {
            var candidate = WithShader(asset, pass, choice.Id);
            var generation = trust.Generation;
            return Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (generation != trust.Generation || !trust.Allows(document))
                {
                    throw new InvalidOperationException(UiLanguage.Get("InspectorPreviewUntrusted"));
                }
                using var program = LoadMaterial(document, candidate);
                token.ThrowIfCancellationRequested();
                return ShaderParameterPreview.List(candidate, program, document.Assets);
            }, token);
        }

        AssetChoice Describe(int index)
        {
            if (index < 0)
            {
                return new(index, null, UiLanguage.Get("MissingSource"), "", "Shader", false);
            }
            var (id, name) = choices[index];
            if (id is null)
            {
                return new(index, null, name, choices.FirstOrDefault(c => c.Id == asset.ShaderId).Name ?? "", "Shader");
            }
            var graph = document.GraphFiles.FirstOrDefault(g => g.Id == id);
            var item = DescribeChoice(reference, index, id, graph is null ? Path.GetFileName(name) : name, false);
            return item with
            {
                Path = graph?.Path ?? name,
                Status = item.Status ?? (!trust.Allows(document) ? UiLanguage.Get("InspectorPreviewUntrusted") : null)
            };
        }

        AssetChoice Preview(AssetChoice choice)
        {
            if (row is null || file is null || !ReferenceEquals(document, Document) || !trust.Allows(document))
            {
                return choice;
            }
            // Preview only the selected item. Apply material changes and record history on confirmation.
            var candidate = WithShader(asset, pass, choice.Id);
            return choice with { Preview = MaterialPreview(file, resource, row, candidate: candidate) };
        }
    }
}
