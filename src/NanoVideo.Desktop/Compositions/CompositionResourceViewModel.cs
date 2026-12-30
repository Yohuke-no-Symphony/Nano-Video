using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Compositions;

internal sealed class CompositionResourceViewModel : ObservableObject, IDisposable
{
    private readonly Func<string, bool, CompositionResourcePlan> prepare;
    private string name;
    private bool deep;
    private CancellationTokenSource? pending;
    private bool closed;

    internal CompositionResourceViewModel(ProjectDocument document, Guid[] clipIds, Guid? trackId, Guid? detachId, string folder,
        string? projectPath = null)
    {
        var track = document.Sequence.Tracks.FirstOrDefault(t => t.Id == trackId);
        var clips = document.Sequence.Tracks.SelectMany(t => t.Clips);
        var target = clips.FirstOrDefault(c => c.Id == detachId);
        var child = document.Timelines.FirstOrDefault(t => t.Id == target?.CompositionId);
        var current = clipIds.Length == 1 ? clips.FirstOrDefault(c => c.Id == clipIds[0])?.Name : track?.Name;
        var suggested = child is not null ? UiLanguage.Format("CopyTimelineName", child.Name) : current;
        if (string.IsNullOrWhiteSpace(suggested) || suggested is "." or ".." ||
            suggested.Any(char.IsControl) || suggested.IndexOfAny(['/', '\\']) >= 0)
        {
            suggested = UiLanguage.Format("NewTimelineName", document.Timelines.Length + 1);
        }
        name = suggested.Trim();
        var names = document.Timelines.Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var suffix = 2; names.Contains($"{folder}/{name}.nvtimeline"); suffix++)
        {
            name = $"{suggested.Trim()} {suffix}";
        }
        IsCopy = detachId.HasValue;
        CanCopyDependencies = child is not null && (child.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.CompositionId.HasValue) ||
            ProjectReferences.Effects(child.Sequence).Any(e => e.GraphId != Guid.Empty) ||
            ProjectReferences.Components(child.Sequence).Any());
        Owner = document.TimelineName;
        prepare = (title, copy) =>
        {
            var plan = detachId is { } clip
                ? CompositionResources.Detach(document, clip, title, folder, copy, projectPath)
                : CompositionResources.Extract(document, clipIds, trackId, title, folder);
            if (projectPath is not null)
            {
                plan.CheckNewFiles(projectPath);
            }
            return plan;
        };
        Refresh(false);
    }

    public string Title => UiLanguage.Get(IsCopy ? "CompositionDetach" : "CompositionExtract");
    public string Hint => UiLanguage.Get(IsCopy ? "CompositionDetachHint" : "CompositionExtractHint");
    public string Owner { get; }
    public bool IsCopy { get; }
    public bool CanCopyDependencies { get; }
    public bool Deep
    {
        get => deep;
        set
        {
            if (SetProperty(ref deep, value))
            {
                Refresh(false);
            }
        }
    }
    public string Name
    {
        get => name;
        set
        {
            if (SetProperty(ref name, value ?? ""))
            {
                Refresh(true);
            }
        }
    }
    public string Range => Plan is { } plan
        ? $"{TimelineRange.Format(plan.Start)}  –  {TimelineRange.Format(plan.Start + plan.Duration)}" : "";
    public bool CanCreate => Plan is not null;
    public bool Busy => pending is not null;
    public string Message { get; private set; } = "";
    public bool HasMessage => Message.Length != 0;
    public CompositionResourceRow[] Rows { get; private set; } = [];
    internal CompositionResourcePlan? Plan { get; private set; }
    internal Task Ready { get; private set; } = Task.CompletedTask;

    private void Refresh(bool typing)
    {
        if (closed)
        {
            return;
        }
        pending?.Cancel();
        pending = new();
        Plan = null;
        Message = "";
        Notify();
        Ready = PrepareAsync(Name.Trim(), Deep, typing, pending);
    }

    private async Task PrepareAsync(string title, bool copy, bool typing, CancellationTokenSource request)
    {
        var token = request.Token;
        try
        {
            if (title.Length == 0 || title is "." or ".." || title.Any(char.IsControl) || title.IndexOfAny(['/', '\\']) >= 0)
            {
                throw new InvalidDataException(UiLanguage.Get("AssetInvalidName"));
            }
            if (typing)
            {
                await Task.Delay(150, token);
            }
            var plan = await Task.Run(() => prepare(title, copy), token);
            token.ThrowIfCancellationRequested();
            Rows = Describe(plan);
            Plan = plan;
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
            {
                Rows = [];
                Message = error.Message;
            }
        }
        finally
        {
            if (!closed && pending == request)
            {
                pending = null;
                Notify();
            }
            request.Dispose();
        }
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(Busy));
        OnPropertyChanged(nameof(Range));
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasMessage));
        OnPropertyChanged(nameof(Rows));
    }

    private static CompositionResourceRow[] Describe(CompositionResourcePlan plan)
    {
        var rows = new List<CompositionResourceRow>();
        var files = AssetIcons.ProjectFiles(plan.Document).ToLookup(file => file.Path, file => file.Icon);
        // The composition manifest uses display names. Aliases can lack extensions or share the same name.
        var media = plan.Document.Assets.ToLookup(asset => asset.Name, asset => AssetIcons.Media(asset));
        void Group(string label, string[] names, ILookup<string, string> icons, bool created = false)
        {
            var heading = UiLanguage.Get(label);
            foreach (var path in names.DefaultIfEmpty(UiLanguage.Get("VariantNoValue")))
            {
                var icon = icons[path].Distinct().Take(2).ToArray() is [var kind] ? kind : "File";
                rows.Add(new(heading, icon, path, created));
                heading = "";
            }
        }
        Group("CompositionCreates", plan.CreatedFiles, files, true);
        Group("CompositionSharedMedia", plan.SharedMedia, media);
        Group("CompositionSharedEffects", plan.SharedEffects, files);
        if (plan.SharedCompositions.Length > 0)
        {
            Group("CompositionSharedChildren", plan.SharedCompositions, files);
        }
        return [.. rows];
    }

    public void Dispose()
    {
        if (closed)
        {
            return;
        }
        closed = true;
        pending?.Cancel();
    }
}
