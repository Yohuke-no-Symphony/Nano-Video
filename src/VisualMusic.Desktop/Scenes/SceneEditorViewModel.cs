using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Scenes;

internal sealed partial class SceneEditorViewModel : ObservableObject
{
    private readonly double current;
    private readonly double aspect;

    public SceneEditorViewModel(ProjectFile file, double currentSeconds)
    {
        current = double.IsFinite(currentSeconds) ? Math.Max(0, currentSeconds) : 0;
        aspect = (double)file.Document.Width / file.Document.Height;
        var images = file.Document.Assets.Where(asset => asset.Kind == AssetKind.Image)
            .Select(asset => new SceneImage(asset.Id, asset.Name, AssetCatalog.Resolve(file, asset)));
        Images = [new(null, "未绑定", null), .. images];
        foreach (var scene in file.Document.Scenes.OrderBy(scene => scene.StartSeconds))
        {
            var image = Images.Find(item => item.Id == scene.ImageId);
            if (image is null)
            {
                image = new(scene.ImageId, "缺失的曲绘", null);
                Images.Add(image);
            }
            Scenes.Add(new(scene, image, aspect));
        }
        Selected = Scenes.LastOrDefault(item => item.StartValue <= current) ?? Scenes.FirstOrDefault();
    }

    public List<SceneImage> Images { get; }
    public ObservableCollection<SceneDraft> Scenes { get; } = [];
    public string Playhead => $"播放头   {current:0.###} s";
    public bool HasSelection => Selected is not null;
    public event Action<SceneDefinition[]?>? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private SceneDraft? selected;

    [ObservableProperty]
    private string error = "";

    [RelayCommand]
    private void Add()
    {
        var time = current;
        var used = Scenes.Select(draft => draft.StartValue).ToHashSet();
        while (used.Contains(time))
        {
            time += 1;
        }

        SceneDraft draft = new(new(Guid.NewGuid(), $"场景 {Scenes.Count + 1}", time), Images[0], aspect);
        Scenes.Add(draft);
        Selected = draft;
        Error = "";
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is not { } draft)
        {
            return;
        }
        var index = Scenes.IndexOf(draft);
        Scenes.Remove(draft);
        Selected = Scenes.Count == 0 ? null : Scenes[Math.Min(index, Scenes.Count - 1)];
        Error = "";
    }

    [RelayCommand]
    private void Save()
    {
        HashSet<double> times = [];
        List<SceneDefinition> result = [];
        foreach (var draft in Scenes)
        {
            try
            {
                var scene = draft.Build();
                if (!times.Add(scene.StartSeconds))
                {
                    throw new InvalidDataException("多个场景使用同一起点，请调整秒数。");
                }
                result.Add(scene);
            }
            catch (InvalidDataException ex)
            {
                Selected = draft;
                Error = ex.Message;
                return;
            }
        }
        CloseRequested?.Invoke(result.OrderBy(scene => scene.StartSeconds).ToArray());
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(null);
}
