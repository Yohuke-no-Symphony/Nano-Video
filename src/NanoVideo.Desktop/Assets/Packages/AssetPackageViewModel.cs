using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetPackageViewModel : ObservableObject
{
    private readonly Dictionary<Guid, AssetPackageRow> all;
    private readonly AssetImportReview? initial;
    private readonly bool modified;
    private string? replacementError;
    private CancellationTokenSource? checking;
    internal Task PendingReview { get; private set; } = Task.CompletedTask;

    internal AssetPackageViewModel(AssetPackageItem[] files, Guid[] roots)
        : this(files, roots, null, false)
    {
    }

    internal AssetPackageViewModel(AssetImportReview review, bool modified)
        : this(review.Package.Manifest.Files.Select(file =>
            new AssetPackageItem(file.Id, file.Path, file.Kind, file.Dependencies, file.IsRoot, file.Length)).ToArray(),
            [], review, modified)
    {
    }

    private AssetPackageViewModel(AssetPackageItem[] files, Guid[] roots, AssetImportReview? review, bool modified)
    {
        this.modified = modified;
        initial = Review = review;
        var items = review?.Items.ToDictionary(item => item.Id);
        all = files.OrderBy(file => file.Path, StringComparer.Ordinal).ToDictionary(file => file.Id,
            file => new AssetPackageRow(this, file, items?.GetValueOrDefault(file.Id)));
        var paths = all.Values.ToDictionary(row => row.Path);
        foreach (var row in all.Values)
        {
            if (paths.TryGetValue(row.Path[..row.Path.LastIndexOf('/')], out var parent))
            {
                row.Parent = parent;
                parent.Children.Add(row);
            }
            row.Requested = row.Available && (roots.Length == 0 || roots.Contains(AssetFolders.Root) ||
                roots.Contains(row.Id) || row.Parent?.Requested == true);
        }
        if (review != null)
        {
            var assets = AssetDatabase.DescribeAssets(review.Target.Document);
            var missing = review.Items.SelectMany(item => item.MissingDependencies).ToHashSet();
            Replacements = review.Package.Manifest.External.Where(item => missing.Contains(item.Id))
                .Select(item => new AssetReplacement(item, assets.Where(asset => asset.Type.ToString() == item.Kind &&
                    !asset.Missing && asset.Path != null &&
                    item.Accepts(review.Target.Document, asset.Id))
                    .ToArray(), Replace)).ToArray();
        }
        RefreshTree();
        Refresh();
    }

    internal AssetImportReview? Review { get; private set; }
    internal Dictionary<Guid, AssetImportAction> Choices => all.Values.ToDictionary(row => row.Id,
        row => row.Option?.Action ?? AssetImportAction.Skip);
    internal Guid[] Selection => all.Values.Where(row => (!row.Branch || row.File.Kind != "Folder") && row.Checked == true)
        .Select(row => row.Id).ToArray();
    public bool Exporting => initial == null;
    public string Title => UiLanguage.Get(Exporting ? "AssetPackageExportAction" : "AssetPackageImportAction");
    public AssetReplacement[] Replacements { get; } = [];
    public bool HasReplacements => Replacements.Length > 0;
    [ObservableProperty]
    private AssetPackageRow[] rows = [];
    [ObservableProperty]
    private bool dependencies = true;
    [ObservableProperty]
    private bool scripts;
    [ObservableProperty]
    private bool ready;
    [ObservableProperty]
    private string count = "";
    [ObservableProperty]
    private string notes = "";

    partial void OnDependenciesChanged(bool value)
    {
        foreach (var row in all.Values)
        {
            row.Excluded = false;
        }
        Refresh();
    }

    partial void OnScriptsChanged(bool value)
    {
        if (value)
        {
            foreach (var row in all.Values.Where(row => row.File.Kind == "Script"))
            {
                row.Excluded = false;
            }
        }
        Refresh();
    }

    private void Replace() => PendingReview = ReviewReplacementsAsync();

    internal void CancelReview() => checking?.Cancel();

    private async Task ReviewReplacementsAsync()
    {
        CancelReview();
        using var request = new CancellationTokenSource();
        checking = request;
        var token = request.Token;
        var selected = Replacements.Where(r => r.Value != Guid.Empty).ToDictionary(r => r.Id, r => r.Value);
        replacementError = null;
        Ready = false;
        Notes = UiLanguage.Get("Tasks.ReviewAssetPackage");
        try
        {
            var updated = await Task.Run(() => initial!.WithReplacements(selected, token), token);
            token.ThrowIfCancellationRequested();
            Review = updated;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            if (!token.IsCancellationRequested)
            {
                replacementError = error.Message;
            }
        }
        finally
        {
            if (checking == request)
            {
                checking = null;
                if (!token.IsCancellationRequested)
                {
                    Refresh();
                }
            }
        }
    }

    internal void RefreshTree()
    {
        var visible = new HashSet<Guid>();
        Rows = all.Values.Where(row => (row.Parent == null || row.Parent.Expanded && visible.Contains(row.Parent.Id))
            && visible.Add(row.Id)).ToArray();
    }

    internal void SelectAll(bool selected)
    {
        foreach (var row in all.Values)
        {
            Mark(row, selected);
            row.Excluded = false;
        }
        if (!selected)
        {
            Scripts = false;
        }
        Refresh();
    }

    internal void Choose(AssetPackageRow row, bool selected, AssetImportAction? action = null)
    {
        var pending = new Queue<AssetPackageRow>();
        pending.Enqueue(row);
        while (pending.TryDequeue(out var current))
        {
            Mark(current, selected);
            if (action == AssetImportAction.Copy && current != row)
            {
                current.SetAction(AssetImportAction.Copy);
            }
            foreach (var child in current.Children)
            {
                pending.Enqueue(child);
            }
        }
        if (selected)
        {
            for (var parent = row.Parent; parent != null; parent = parent.Parent)
            {
                if (!Exporting || parent.File.Kind == "Folder")
                {
                    Mark(parent, true);
                }
            }
        }
        Refresh();
    }

    private static void Mark(AssetPackageRow row, bool selected)
    {
        row.Requested = selected && row.Available;
        row.Excluded = !selected;
        row.SetEnabled(row.Requested);
    }

    private void Refresh()
    {
        var selected = all.Values.Where(row => row.Requested ||
            Scripts && row.File.Kind == "Script" && row.Available && !row.Excluded).Select(row => row.Id).ToHashSet();
        var reasons = new Dictionary<Guid, string>();
        var notes = new List<string>();
        if (Review == null)
        {
            var queue = new Queue<Guid>(selected);
            while (queue.TryDequeue(out var id))
            {
                var row = all[id];
                foreach (var dependency in row.File.Dependencies)
                {
                    if (!all.TryGetValue(dependency, out var child) || !child.Available || child.Excluded || !Dependencies)
                    {
                        continue;
                    }
                    if (selected.Add(dependency))
                    {
                        reasons[dependency] = row.Path;
                        queue.Enqueue(dependency);
                    }
                }
            }
        }
        foreach (var row in all.Values.Reverse())
        {
            var folder = row.Branch && row.File.Kind == "Folder";
            row.Checked = folder
                ? row.Children.All(child => child.Checked == true) ? true
                    : row.Children.All(child => child.Checked == false) ? false : null
                : selected.Contains(row.Id);
            if (folder)
            {
                if (row.Checked != false)
                {
                    selected.Add(row.Id);
                }
                else
                {
                    selected.Remove(row.Id);
                }
                row.SetEnabled(row.Checked != false);
            }
            row.Detail = !row.Available ? UiLanguage.Get("Missing") : reasons.TryGetValue(row.Id, out var path)
                ? UiLanguage.Format("AssetPackageRequired", path) : "";
        }
        var chosen = all.Values.Where(row => selected.Contains(row.Id)).ToArray();
        Count = UiLanguage.Format("AssetPackageFiles", chosen.Length, AssetPackageRow.FormatSize(chosen.Sum(r => r.File.Length)));
        Ready = chosen.Length > 0;
        if (Review != null)
        {
            var choices = Choices;
            var paths = Review.TargetPaths(choices);
            foreach (var row in all.Values)
            {
                row.Detail = paths[row.Id];
            }
            var missing = Review.MissingDependencies(choices).ToHashSet();
            Ready = checking == null && replacementError == null && missing.Count == 0 && choices.Values.Any(action =>
                action is AssetImportAction.Import or AssetImportAction.Update or AssetImportAction.Copy);
            if (replacementError != null)
            {
                notes.Add(replacementError);
            }
            foreach (var id in missing)
            {
                var path = all.GetValueOrDefault(id)?.Path ??
                    Review.Package.Manifest.External.FirstOrDefault(item => item.Id == id)?.Path ?? id.ToString();
                notes.Add(UiLanguage.Format("AssetPackageMissing", path) + " ← " +
                    string.Join(", ", chosen.Where(row => row.File.Dependencies.Contains(id)).Select(row => row.Name)));
            }
            var affected = chosen.Where(r => r.Option?.Action == AssetImportAction.Update)
                .SelectMany(row => row.Item!.AffectedPaths).Distinct().ToArray();
            if (affected.Length > 0)
            {
                notes.Add(UiLanguage.Format("AssetPackageAffected", string.Join(", ", affected)));
            }
            if (Review.Package.ContainsCode)
            {
                notes.Add(UiLanguage.Get("AssetPackageCodeHint"));
            }
            if (modified)
            {
                notes.Add(UiLanguage.Get("AssetPackageSaveHint"));
            }
        }
        else
        {
            foreach (var id in chosen.SelectMany(row => row.File.Dependencies).Distinct().Except(selected))
            {
                notes.Add(UiLanguage.Format("AssetPackageExternal", all.GetValueOrDefault(id)?.Path ?? id.ToString()));
            }
        }
        Notes = string.Join(Environment.NewLine, notes);
    }
}
