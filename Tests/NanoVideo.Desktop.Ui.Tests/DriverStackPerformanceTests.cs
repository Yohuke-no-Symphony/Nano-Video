using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class DriverStackPerformanceTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void CollapsedStackDefersDescriptionsAndStepUpdatesUntilExpanded()
    {
        var drivers = Enumerable.Range(0, 32).Select(i => new PropertyDriver(Guid.NewGuid(), DriverOperation.Add)
        {
            Source = new(Guid.NewGuid(), $"Source-{i}")
        }).ToArray();
        var first = new PropertyResult(1, 2, [.. drivers.Select(d => new DriverStep(d, 1, 2, true))]);
        var second = new PropertyResult(1, 3, [.. drivers.Select(d => new DriverStep(d, 2, 3, true))]);
        var descriptions = 0;
        var states = new List<bool>();
        var model = new DriverStackViewModel(drivers, false, states.Add, driver =>
        {
            descriptions++;
            return driver.Source!.Value.Property;
        }, _ => Assert.Fail(), _ => Assert.Fail());
        var built = descriptions;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 120; i++)
        {
            model.Update(i % 2 == 0 ? first : second, null);
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        var view = new DriverStackView { DataContext = model };
        var window = new Window { Width = 350, Height = 480, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var collapsed = descriptions;
            var initialLists = view.GetVisualDescendants().OfType<ItemsControl>().Count();
            Assert.Equal(new PropertyValue(1).ToString(), model.Manual);
            Assert.Equal(new PropertyValue(3).ToString(), model.Result);
            model.Expand.Execute(null);
            window.UpdateLayout();
            var expanded = descriptions;
            Assert.Single(view.GetVisualDescendants().OfType<ItemsControl>());
            var steps = model.Steps;
            Assert.Equal(drivers.Length, steps.Length);
            Assert.Equal("Source-0", steps[0].Source);
            Assert.Equal("2 → 3", steps[0].Result);
            var updates = 0;
            steps[0].PropertyChanged += (_, _) => updates++;
            model.Expand.Execute(null);
            model.Update(first, "missing");
            Assert.Equal("missing", model.Error);
            Assert.Equal(new PropertyValue(2).ToString(), model.Result);
            var hiddenUpdates = updates;
            model.Expand.Execute(null);
            window.UpdateLayout();
            Assert.Same(steps, model.Steps);
            Assert.Equal("1 → 2", steps[0].Result);
            Assert.Equal("missing", model.Error);
            Assert.Equal([true, false, true], states);
            output.WriteLine($"32 drivers, 120 folded updates: {bytes} bytes; descriptions at construction {built}, " +
                $"folded {collapsed}, expanded {expanded}, reopened {descriptions}; hidden step updates {hiddenUpdates}.");
            Assert.Equal(0, built);
            Assert.Equal(0, collapsed);
            Assert.Equal(0, initialLists);
            Assert.Equal(drivers.Length, expanded);
            Assert.Equal(expanded, descriptions);
            Assert.Equal(0, hiddenUpdates);
            Assert.Equal(1, updates);
            model.Update(new(4, 4, []), null);
            Assert.Null(model.Error);
            Assert.Equal("—", steps[0].Result);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReadingStepsExplicitlyWhileFoldedKeepsTheStackClosedAndCommandsUsable()
    {
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add);
        PropertyDriver[]? saved = null;
        var model = new DriverStackViewModel([driver], false, _ => Assert.Fail(), _ => "Value",
            next => saved = next, _ => Assert.Fail());
        model.Update(new(1, 5, [new(driver, 4, 5, true)]), null);
        var step = Assert.Single(model.Steps);
        Assert.Equal("→ 5", step.Result);
        step.Toggle.Execute(null);
        Assert.False(Assert.Single(saved!).Enabled);
        Assert.False(model.Expanded);
        Assert.Same(step, Assert.Single(model.Steps));
    }
}
