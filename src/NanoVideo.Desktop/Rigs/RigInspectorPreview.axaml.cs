using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigInspectorPreview : UserControl
{
    private readonly ProjectFile file;
    private readonly ProjectResource resource;
    private readonly RigMotionDraft? draft;
    private CancellationTokenSource? loading;
    private bool visible;
    private Guid? targetId;
    private double position;

    internal RigInspectorPreview(ProjectFile file, ProjectResource resource)
    {
        this.file = file;
        this.resource = resource;
        InitializeComponent();
        DataContext = null;
        Name = "RigInspectorPreview";
        Tag = resource.Id;
        Height = 176;
        if (RigResources.IsMotion(resource))
        {
            try
            {
                draft = RigMotionDraft.Read(resource);
                targetId = draft.RigId;
                Target.IsVisible = true;
                Height = draft.Duration > 0 ? 232 : 204;
            }
            catch (InvalidDataException error)
            {
                Status(error.Message);
                return;
            }
        }
        _ = new InspectorVisibility(this, shown =>
        {
            visible = shown;
            Refresh();
        });
    }

    internal Guid? SourceRig => draft?.RigId;
    internal Task Ready { get; private set; } = Task.CompletedTask;

    internal void PreviewOn(Guid rig)
    {
        if (targetId != rig)
        {
            targetId = rig;
            Release();
            Refresh();
        }
    }

    private void Refresh()
    {
        if (!visible)
        {
            Release();
        }
        else if (loading is null && DataContext is null)
        {
            Ready = LoadAsync(targetId);
        }
    }

    private void Release()
    {
        loading?.Cancel();
        loading = null;
        if (DataContext is RigInspectorPreviewModel model)
        {
            position = model.Position;
            DataContext = null;
            model.Dispose();
        }
    }

    private void Status(string message)
    {
        RigPreviewStatus.Text = message;
        RigPreviewStatus.IsVisible = message.Length > 0;
    }

    private async Task LoadAsync(Guid? rig)
    {
        using var pending = loading = new();
        RigInspectorPreviewModel? model = null;
        try
        {
            Status("");
            model = await Task.Run(() => new RigInspectorPreviewModel(file, resource, draft, rig, pending.Token),
                pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            model.Position = position;
            DataContext = model;
            Status(model.Warning);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!pending.IsCancellationRequested)
            {
                Status(error.Message);
            }
        }
        finally
        {
            if (loading == pending)
            {
                loading = null;
            }
            if (model != DataContext)
            {
                model?.Dispose();
            }
        }
    }
}
