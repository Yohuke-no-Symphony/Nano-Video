using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.Timeline;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<Guid, Button> soloButtons = [];
    private TimelinePanel tracks = null!;
    private double soloOffset;

    private void ShowTracks(FramePipeline current)
    {
        soloButtons.Clear();
        var assets = Document.Assets.Where(asset => TimelineFiles.IsTrack(Document, asset))
            .OrderByDescending(asset => asset.Id == Document.MasterId).ToArray();
        tracks.SetTracks(assets.Length, Document.Scenes.Select(scene =>
            scene with { StartSeconds = scene.StartSeconds - AnimationStart }).ToArray());
        foreach (var asset in assets)
        {
            var master = asset.Id == Document.MasterId;
            var audio = asset.Kind == AssetKind.Audio;
            var color = master ? "#73D8C1" : audio ? "#76B7D7" : "#CCAFEB";
            var name = TransportBar.Text(asset.Name, Brush.Parse("#E1E5E7"));
            ToolTip.SetTip(name, asset.Name);
            var kind = WorkbenchIcon.Create(master ? "Waveform" : audio ? "Audio" : "Midi", 15, color);
            var title = new Grid { ColumnDefinitions = new("18,*"), ColumnSpacing = 5, Children = { kind, name } };
            Grid.SetColumn(name, 1);
            var header = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { title } };
            if (master)
            {
                var label = TransportBar.Text("主音轨", Brush.Parse(color));
                label.FontSize = 11;
                label.Margin = new(23, 0, 0, 0);
                header.Children.Add(label);
                var primary = new AudioTimeline(transport, current.Peaks(asset.Id), Document.Range.Start, current.SourceDuration) { Name = "MasterWaveform" };
                ToolTip.SetTip(primary, "点击或拖动定位");
                tracks.AddTrack(header, primary, 40);
                continue;
            }

            var strip = new TrackStrip(transport, current.TrackLength(asset.Id), asset.OffsetSeconds,
                current.Peaks(asset.Id), current.Performance(asset.Id)?.Score, Document.Range.Start, AnimationStart) { Cursor = new(StandardCursorType.SizeWestEast) };
            ToolTip.SetTip(strip, "点击定位，左右拖动调整偏移");
            strip.Moved += seconds => ReplaceAsset(asset with { OffsetSeconds = Math.Round(seconds, 4) });
            var value = new TextBox
            {
                Name = "OffsetMilliseconds", Width = 67, Text = (asset.OffsetSeconds * 1000).ToString("0.###"),
                FontSize = 11, MinHeight = 22, Height = 23, Padding = new(5, 1),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(value, $"{asset.Name} 偏移毫秒");
            ToolTip.SetTip(value, "偏移毫秒，正值延后，回车应用，Esc 还原");
            strip.OffsetPreview += seconds => value.Text = ((seconds ?? asset.OffsetSeconds) * 1000).ToString("0.###");
            value.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    if (double.TryParse(value.Text, out var ms) && double.IsFinite(ms))
                    {
                        ReplaceAsset(asset with { OffsetSeconds = ms / 1000 });
                    }
                    else
                    {
                        value.SelectAll();
                    }
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    value.Text = (asset.OffsetSeconds * 1000).ToString("0.###");
                    e.Handled = true;
                }
            };
            var controls = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 5, Margin = new(22, 0, 0, 0),
                Children = { value, TransportBar.Text("ms") }
            };
            if (audio)
            {
                var solo = WorkbenchIcon.Button("Headphones", $"独听 {asset.Name}", () => _ = RunAsync(() => SoloAsync(asset)));
                solo.Name = "SoloTrack";
                solo.Height = 23;
                solo.MinHeight = 22;
                soloButtons[asset.Id] = solo;
                controls.Children.Add(solo);
            }
            header.Children.Add(controls);
            tracks.AddTrack(header, strip, 47);
        }
    }

    private void SelectSolo(ProjectAsset? asset)
    {
        transport.SoloId = asset?.Id;
        soloOffset = asset?.OffsetSeconds ?? 0;
        foreach (var (id, button) in soloButtons)
        {
            var selected = id == asset?.Id;
            button.Background = selected ? Brush.Parse("#255349") : Brushes.Transparent;
            ((WorkbenchIcon)button.Content!).Foreground = Brush.Parse(selected ? "#73D8C1" : "#B8C1C5");
            ToolTip.SetTip(button, selected ? "退出独听" : "独听此音轨");
        }
        transport.Status = asset == null ? "" : "独听   " + asset.Name;
    }

    private Task SoloAsync(ProjectAsset asset)
    {
        if (File is not { } file)
        {
            return Task.CompletedTask;
        }
        if (transport.SoloId == asset.Id)
        {
            var playing = player.IsPlaying;
            player.Stop();
            playbackTimer.Stop();
            transport.Playing = false;
            SelectSolo(null);
            return playing ? TogglePlayback() : Task.CompletedTask;
        }
        player.Play(AssetCatalog.Resolve(file, asset), Math.Max(0, position + Document.Range.Start - asset.OffsetSeconds));
        SelectSolo(asset);
        transport.Playing = true;
        playbackTimer.Start();
        return Task.CompletedTask;
    }
}
