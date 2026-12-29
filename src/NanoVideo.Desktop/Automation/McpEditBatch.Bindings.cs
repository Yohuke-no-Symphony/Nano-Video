using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument EditDriver(McpPropertyTarget target, McpEditArguments input, string op, string key)
    {
        var field = target.Field(call.Studio, key);
        if (!field.Drivable || !field.Value.HasValue)
        {
            throw McpInputs.Invalid("field");
        }
        if (input.Optional("mode") == "inherit")
        {
            if (op != "binding_remove" || target.Outer is null || input.Has("bindingId"))
            {
                throw McpInputs.Invalid("mode");
            }
            results.Add(new { op, target.ObjectId, field = key, mode = "inherit" });
            return target.Override(key, local => local.InheritDrivers());
        }
        var id = input.MaybeId("bindingId");
        var existing = field.Drivers.SingleOrDefault(d => d.Id == id);
        if (id is { } requested && existing is null)
        {
            throw Missing("bindingId", requested);
        }
        PropertyDriver[] next;
        if (op == "binding_remove")
        {
            if (id is null)
            {
                throw McpInputs.Invalid("bindingId");
            }
            next = field.Drivers.Where(d => d.Id != id).ToArray();
        }
        else
        {
            if (existing is not null && input.Has("tempId"))
            {
                throw McpInputs.Invalid("tempId");
            }
            id ??= Register(input, Guid.NewGuid());
            var driver = Driver(target, input, existing ?? new(id.Value, DriverOperation.Replace), field.Value.Value.Count,
                existing is null);
            next = existing is null ? [.. field.Drivers, driver] : field.Drivers.Select(d => d.Id == id ? driver : d).ToArray();
        }
        affected.Add(id.Value);
        results.Add(new { op, target.ObjectId, field = key, bindingId = id, target.InstancePath });
        if (target.Outer is { } outer)
        {
            var source = CompositionGraph.Resolve(target.Root, outer with
            {
                PropertyOverrides = [], TextOverrides = [], ImageOverrides = []
            });
            var address = target.Address(key);
            var original = call.Studio.CompositionFields(source, [address]).Single(f => f.Address == address);
            return target.Override(key, local => CompositionProperties.ChangeDrivers(local, original.Drivers, next));
        }
        return target.Root with
        {
            Sequence = PropertyBindings.Set(target.Root.Sequence, field.Address.Target, next)
        };
    }

    private PropertyDriver Driver(McpPropertyTarget target, McpEditArguments input, PropertyDriver basis, int count, bool create)
    {
        var inputs = new[] { "source", "controllerId", "value" }.Count(input.Has);
        var operation = input.Has("operation") ? input.Kind<DriverOperation>("operation") : basis.Operation;
        if (inputs > 1 || create && inputs == 0 && operation != DriverOperation.Clamp ||
            input.Has("output") && !input.Has("controllerId") || input.Has("controllerId") && !input.Has("output"))
        {
            throw McpInputs.Invalid("source");
        }
        var driver = basis with
        {
            Operation = operation,
            Weight = input.Has("weight") ? input.Number("weight") : basis.Weight,
            Enabled = input.Flag("enabled", basis.Enabled),
            Channel = input.Has("channel") ? input.Integer("channel") : inputs == 0 ? basis.Channel : null
        };
        if (inputs != 0)
        {
            driver = driver with { Source = null, ControllerId = null, Output = "" };
            if (input.Has("source"))
            {
                var data = input.Object("source");
                if (data.Data.EnumerateObject().Count() != 2)
                {
                    throw McpInputs.Invalid("source");
                }
                driver = driver with { Source = new(data.Id("objectId"), data.Text("field")) };
            }
            else if (input.Has("controllerId"))
            {
                driver = driver with { ControllerId = input.Id("controllerId"), Output = input.Text("output") };
            }
            else
            {
                driver = driver with { Value = input.Value("value") };
            }
        }
        var dimensions = driver.Value.Count;
        if (driver.Source is { } reference)
        {
            var source = call.Studio.CompositionFields(target.Document, objectId: reference.ObjectId)
                .SingleOrDefault(f => f.Address.Target == reference && f.Drivable && f.Value.HasValue);
            dimensions = source?.Value?.Count ?? throw new McpFailure("invalid_reference",
                "Unknown driver source property.", new { source = reference });
        }
        else if (driver.ControllerId is { } id)
        {
            var output = call.Studio.ControllerSources(target.Document).FirstOrDefault(s => s.Matches(driver))
                ?? throw new McpFailure("invalid_reference", "Unknown signal or component output.", new { controllerId = id, driver.Output });
            dimensions = output.Channels;
        }
        if (driver.Channel.HasValue ? driver.Channel < 0 || driver.Channel >= dimensions :
            dimensions != 1 && dimensions != count)
        {
            throw McpInputs.Invalid("channel");
        }
        return driver;
    }
}
