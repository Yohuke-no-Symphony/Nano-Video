using Avalonia.Headless.XUnit;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class DriverSourcePerformanceTests
{
    [AvaloniaFact]
    public void ExpandedStackResolvesItsDistinctSourcesInOnePassAndStopsAfterTheLastMatch()
    {
        var owner = Guid.NewGuid();
        var address = new PropertyReference(owner, "Position");
        var property = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Source = address };
        var output = new PropertyDriver(Guid.NewGuid(), DriverOperation.Multiply) { ControllerId = owner, Output = "Peak" };
        var drivers = Enumerable.Range(0, 32).Select(_ => property with { Id = Guid.NewGuid() })
            .Append(output).Append(output with { Id = Guid.NewGuid(), Output = "Energy" }).ToArray();
        var passes = 0;
        var visited = 0;
        IEnumerable<DriverSource> Sources()
        {
            passes++;
            foreach (var source in new DriverSource[]
            {
                new("Unrelated", 1, new(owner, "Opacity")),
                new("First", 2, address),
                new("Duplicate", 2, address),
                new("Energy", 1, ControllerId: owner, Output: "Energy"),
                new("Peak", 1, ControllerId: owner, Output: "Peak"),
                new("Last", 1, new(owner, "Scale"))
            })
            {
                visited++;
                yield return source;
            }
        }
        var labels = new DriverSourceLabels(drivers, Sources);
        var model = new DriverStackViewModel(drivers, false, _ => { }, labels.Describe, _ => Assert.Fail(), _ => Assert.Fail());
        Assert.Equal(0, passes);
        model.Expand.Execute(null);
        Assert.Equal(1, passes);
        Assert.Equal(5, visited);
        Assert.All(model.Steps[..^2], row => Assert.Equal("First", row.Source));
        Assert.Equal("Peak", model.Steps[^2].Source);
        Assert.Equal("Energy", model.Steps[^1].Source);
        model.Expand.Execute(null);
        model.Expand.Execute(null);
        Assert.Equal(1, passes);
        Assert.Equal(5, visited);
    }

    [AvaloniaFact]
    public void ConstantsAndClampNeedNoSourcesAndMissingOutputsShareOneLookup()
    {
        var passes = 0;
        IEnumerable<DriverSource> Sources()
        {
            passes++;
            return [];
        }
        var constant = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Value = 4 };
        var clamp = new PropertyDriver(Guid.NewGuid(), DriverOperation.Clamp) { Minimum = 0, Maximum = 3 };
        var missing = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { ControllerId = Guid.NewGuid(), Output = "Gone" };
        var labels = new DriverSourceLabels([constant, clamp, missing], Sources);
        Assert.Equal("4", labels.Describe(constant));
        Assert.Equal("0 … 3", labels.Describe(clamp));
        Assert.Equal(0, passes);
        Assert.Equal(UiLanguage.Get("MusicMissing"), labels.Describe(missing));
        Assert.Equal(UiLanguage.Get("MusicMissing"), labels.Describe(missing));
        Assert.Equal(1, passes);
    }
}
