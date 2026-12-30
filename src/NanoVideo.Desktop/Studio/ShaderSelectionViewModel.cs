using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class ShaderSelectionViewModel : AssetSelectionViewModel, IDisposable
{
    private readonly Func<AssetChoice, AssetChoice> preview;
    private readonly Func<AssetChoice, CancellationToken, Task<ShaderParameterPreview[]>> inspect;
    private CancellationTokenSource? pending;
    private bool disposed;

    public ShaderSelectionViewModel(AssetChoice[] choices, int current, string material, int references,
        Func<AssetChoice, AssetChoice> preview,
        Func<AssetChoice, CancellationToken, Task<ShaderParameterPreview[]>> inspect) : base(choices, current)
    {
        this.preview = preview;
        this.inspect = inspect;
        Material = material;
        References = UiLanguage.Format("MaterialShared", references);
        Current = Matches.FirstOrDefault(c => c.IsCurrent) is { } active ? preview(active) : null;
        HasGraphs = choices.Any(c => c.IsGraph);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Selected))
            {
                Refresh();
            }
        };
        Refresh();
    }

    public string Material { get; }
    public string References { get; }
    public AssetChoice? Current { get; }
    public bool HasGraphs { get; }
    public bool Compare => Current is not null && Candidate is { IsCurrent: false };
    public bool ShowEmpty => !Busy && Error is null && Parameters.Length == 0 && Candidate is { Preview: not null };
    public override bool CanChoose => base.CanChoose && Selected is { IsCurrent: false } && !Busy && Error is null;

    [ObservableProperty]
    private int category;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Compare))]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private AssetChoice? candidate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private ShaderParameterPreview[] parameters = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private bool busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private string? error;

    partial void OnCategoryChanged(int value) => Filter();

    protected override bool Includes(AssetChoice item) => Category switch
    {
        1 => !item.IsGraph,
        2 => item.IsGraph,
        _ => true
    };

    private void Refresh()
    {
        pending?.Cancel();
        pending = null;
        Parameters = [];
        Error = null;
        Busy = false;
        Candidate = Selected is { } selected && !disposed ? preview(selected) : null;
        if (Candidate is { Available: true, Preview: not null } choice)
        {
            Busy = true;
            pending = new();
            _ = InspectAsync(choice, pending);
        }
    }

    private async Task InspectAsync(AssetChoice choice, CancellationTokenSource request)
    {
        using (request)
        {
            try
            {
                var rows = await inspect(choice, request.Token);
                if (pending == request)
                {
                    Parameters = rows;
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (pending == request)
                {
                    Error = ex.Message;
                }
            }
            finally
            {
                if (pending == request)
                {
                    pending = null;
                    Busy = false;
                }
            }
        }
    }

    public void Dispose()
    {
        disposed = true;
        pending?.Cancel();
        pending = null;
    }
}
