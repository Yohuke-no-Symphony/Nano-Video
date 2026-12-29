using NanoVideo.Application.Library;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Effects;

internal sealed class EffectImportViewModel
{
    internal EffectImportViewModel(EffectImportReview review, bool modified)
    {
        var manifest = review.Package.Manifest;
        Name = manifest.Name;
        Count = UiLanguage.Format("EffectPackageFiles", manifest.Files.Length);
        CanUpdate = review.CanUpdate;
        CanReuse = review.Reusable.Count > 0;
        ReuseLabel = UiLanguage.Format("EffectPackageReuse", review.Reusable.Count);
        Rows = manifest.Files.Select(file => new EffectPackageRow(file.Kind switch
        {
            "Graph" => "Graph", "Script" => file.Script!.Kind == "Shader" ? "Shader" : "Code",
            "Texture" => "Image", "Font" => "TextLayer", _ => "File"
        }, file.Path, review.Reusable.ContainsKey(file.Id))).ToArray();
        var lines = new List<string>();
        void Add(string key, IEnumerable<string> values)
        {
            var text = string.Join(" · ", values);
            if (text.Length > 0)
            {
                lines.Add(UiLanguage.Format(key, text));
            }
        }
        Add("EffectPackageInputs", manifest.Inputs.Where(input => input.RequiresBinding).Select(input => input.Label));
        Add("EffectPackageNames", review.NameConflicts);
        Add("EffectPackageClasses", review.ClassConflicts);
        Add("EffectPackageInputChanges", review.ChangedInputs);
        if (review.Existing != null)
        {
            lines.Add(review.CanUpdate ? UiLanguage.Format("EffectPackageReplaceHint", review.Existing.Name)
                : UiLanguage.Get("EffectPackagePortConflict"));
        }
        if (review.Package.ContainsCode)
        {
            lines.Add(UiLanguage.Get("EffectPackageCodeHint"));
        }
        if (modified)
        {
            lines.Add(UiLanguage.Get("EffectPackageSaveHint"));
        }
        Notes = string.Join(Environment.NewLine, lines);
    }

    public string Name { get; }
    public string Count { get; }
    public string Notes { get; }
    public bool HasNotes => Notes.Length != 0;
    public bool CanUpdate { get; }
    public bool CanReuse { get; }
    public bool Reuse { get; set; }
    public string ReuseLabel { get; }
    public EffectPackageRow[] Rows { get; }
}
