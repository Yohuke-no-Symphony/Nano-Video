using Avalonia.Input;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

// An object ID is only meaningful within its original project session and timeline snapshot.
internal sealed record TimelineObjectDrag(Guid ProjectId, ProjectDocument Document, Guid Id)
{
    internal static DataFormat<TimelineObjectDrag> Format { get; } =
        DataFormat.CreateInProcessFormat<TimelineObjectDrag>("NanoVideo.TimelineObject");
    private static readonly DataFormat<string> label =
        DataFormat.CreateStringApplicationFormat("NanoVideo.TimelineObject.Label");

    internal DataTransfer CreateData()
    {
        var item = DataTransferItem.Create(Format, this);
        item.Set(label, Id.ToString("N"));
        var data = new DataTransfer();
        data.Add(item);
        return data;
    }

    public async Task StartAsync(PointerPressedEventArgs pressed)
    {
        using var data = CreateData();
        await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy);
    }
}
