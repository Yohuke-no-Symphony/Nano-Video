using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class CompositionPropertyTests
{
    [Fact]
    public void UnpublishingLegacyFieldsKeepsEditsBoundToTheirLayerUntilIndividuallyReset()
    {
        var original = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/original.png");
        var alternate = original with { Id = Guid.NewGuid(), Path = "Assets/alternate.png" };
        var revised = original with { Id = Guid.NewGuid(), Path = "Assets/revised.png" };
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = new("Source") };
        var image = new Clip(Guid.NewGuid(), "Artwork", ClipKind.Image, 1, 1) { AssetId = original.Id };
        var text = new CompositionAddress(new(title.Id, nameof(TextLayer.Content)));
        var art = new CompositionAddress(new(image.Id, nameof(Clip.AssetId)));
        var card = Timeline("Card", title, image);
        var visible = CompositionProperties.Expose(CompositionProperties.Expose(card.Sequence, text, "Title"), art, "Image");
        var first = CompositionProperties.Change(Instance(card), text, p => p with { Text = "Instance" }, true);
        first = CompositionProperties.Change(first, art, p => p with { AssetId = alternate.Id }, true);
        Assert.Equal("Instance", first.TextOverrides[title.Id]);
        Assert.Equal(alternate.Id, first.ImageOverrides[image.Id]);
        card = card with { Sequence = CompositionProperties.Expose(CompositionProperties.Expose(visible, text, null), art, null) };
        Assert.Empty(CompositionProperties.Published(card.Sequence));
        var document = Project(Timeline("Show", first), card) with { Assets = [original, alternate, revised] };
        Clip[] Read(Clip instance) => CompositionGraph.Resolve(document, instance).Sequence.Tracks[0].Clips;
        Assert.Equal("Instance", Read(first)[0].Text!.Content);
        Assert.Equal(alternate.Id, Read(first)[1].AssetId);
        var changed = CompositionProperties.Change(first, text, p => p with { Text = "Revised" });
        changed = CompositionProperties.Change(changed, art, p => p with { AssetId = revised.Id });
        Assert.Equal("Revised", Read(changed)[0].Text!.Content);
        Assert.Equal(revised.Id, Read(changed)[1].AssetId);
        var reset = CompositionProperties.Change(changed, text, p => p.InheritValue());
        Assert.Equal("Source", Read(reset)[0].Text!.Content);
        Assert.Equal(revised.Id, Read(reset)[1].AssetId);
        reset = CompositionProperties.Change(reset, art, p => p.InheritValue());
        Assert.Equal(original.Id, Read(reset)[1].AssetId);
        Assert.Empty(reset.TextOverrides);
        Assert.Empty(reset.ImageOverrides);
        Assert.Empty(reset.PropertyOverrides);
    }

    [Fact]
    public void EditingAFormerImageAsVideoMigratesOnlyTheMatchingLegacyAddress()
    {
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/old.png");
        var original = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/clip.mp4");
        var replacement = original with { Id = Guid.NewGuid(), Path = "Assets/new.mp4" };
        var video = new Clip(Guid.NewGuid(), "Poster", ClipKind.Video, 0, 2) { AssetId = original.Id };
        var card = Timeline("Card", video);
        var asset = new CompositionAddress(new(video.Id, nameof(Clip.AssetId)));
        var text = new CompositionAddress(new(video.Id, nameof(TextLayer.Content)));
        var instance = Instance(card) with
        {
            ImageOverrides = new() { [video.Id] = image.Id }, TextOverrides = new() { [video.Id] = "Earlier title" }
        };
        var document = Project(Timeline("Show", instance), card) with { Assets = [image, original, replacement] };
        var changed = CompositionProperties.Change(instance, asset, p => p with { AssetId = replacement.Id });
        Assert.Equal(replacement.Id, CompositionGraph.Resolve(document, changed).Sequence.Tracks[0].Clips[0].AssetId);
        Assert.Empty(changed.ImageOverrides);
        Assert.Equal(asset, Assert.Single(changed.PropertyOverrides).Address);
        Assert.Equal("Earlier title", changed.TextOverrides[video.Id]);
        var cleaned = CompositionProperties.Change(changed, text, p => p.InheritValue());
        Assert.Equal(asset, Assert.Single(CompositionProperties.LocalAddresses(cleaned)));
        var reset = CompositionProperties.Change(cleaned, asset, p => p.InheritValue());
        Assert.Empty(CompositionProperties.LocalAddresses(reset));
        Assert.Equal(original.Id, CompositionGraph.Resolve(document, reset).Sequence.Tracks[0].Clips[0].AssetId);
        Assert.Equal(image.Id, instance.ImageOverrides[video.Id]);
    }

    [Fact]
    public void InstanceChangesAndRevertsFontAndFaceTogetherWithoutExposingSystemFamilies()
    {
        var styleId = Guid.NewGuid();
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Heading.ttc");
        var style = new TextStyle { Family = "Serif", FontAssetId = font.Id, FaceIndex = 3 };
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("One") { StyleId = styleId } };
        var card = Timeline("Card", title);
        var instance = Instance(card);
        var document = Project(Timeline("Show", instance), card) with
        {
            Resources = [font, new(styleId, "Assets/Heading.nvstyle", JsonSerializer.Serialize(new TextStyleAsset(styleId, style)))]
        };
        TextLayer Read(Clip clip) => TextStyles.Resolve(CompositionGraph.Resolve(document, clip).Sequence.Tracks[0].Clips[0].Text!,
            document.Resources);
        var family = new CompositionAddress(new(title.Id, nameof(TextStyle.Family)));
        Assert.DoesNotContain(CompositionProperties.Fields(CompositionGraph.Resolve(document, instance)), f => f.Address == family);
        Assert.Throws<ArgumentException>(() => CompositionProperties.Change(instance, family, p => p with { Text = "Sans" }));
        var address = new CompositionAddress(new(title.Id, nameof(TextStyle.FontAssetId)));
        var face = new CompositionAddress(new(title.Id, nameof(TextStyle.FaceIndex)));
        var updated = CompositionProperties.Change(instance, address, p => p with { FontAssetId = DefaultFonts.SerifId });
        Assert.Equal(DefaultFonts.SerifId, Read(updated).FontAssetId);
        Assert.Equal(0, Read(updated).FaceIndex);
        updated = CompositionProperties.Change(updated, face, p => p with { Value = 1 });
        Assert.Same(updated, CompositionProperties.Change(updated, address, p => p with { FontAssetId = DefaultFonts.SerifId }));
        Assert.Equal(1, Read(updated).FaceIndex);
        Assert.Equal(font.Id, Read(instance).FontAssetId);
        var restored = CompositionProperties.Change(updated, address, p => p.InheritValue());
        Assert.Empty(restored.PropertyOverrides);
        Assert.Equal(3, Read(restored).FaceIndex);
        Assert.Empty(CompositionProperties.Change(updated, face, p => p.InheritValue()).PropertyOverrides);
    }

    [Fact]
    public void TemplateCopiesAnInstanceOnlyFontAndNormalizesLegacyEmptyFontReferences()
    {
        var folder = Directory.CreateTempSubdirectory("nv-instance-font-");
        try
        {
            var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("Card") };
            var card = Timeline("Card", title);
            var address = new CompositionAddress(new(title.Id, nameof(TextStyle.FontAssetId)));
            card = card with { Sequence = CompositionProperties.Expose(card.Sequence, address, "Heading") };
            var font = new ProjectResource(Guid.NewGuid(), "Assets/Heading.ttf");
            var instance = CompositionProperties.Change(Instance(card), address, p => p with { FontAssetId = font.Id });
            var root = Timeline("Show", instance);
            var package = ProjectCreationService.Create(folder.FullName, Project(root, card));
            File.WriteAllText(Path.Combine(package.DirectoryPath, font.Path), "test font");
            package = ProjectStore.Persist(package with { Document = package.Document with { Resources = [font] } });
            Assert.True(ResourceReferences.IsReferenced(package.Document, font.Id));
            Assert.DoesNotContain(font.Id, ProjectReferences.Media(package.Document.Sequence));
            Assert.Contains(font.Path, CompositionResources.Detach(package.Document, instance.Id, "Copy").SharedEffects);
            Assert.Throws<ArgumentException>(() => CompositionProperties.Change(instance, address, p => p with { FontAssetId = Guid.Empty }));
            var legacy = JsonSerializer.Serialize(new CompositionOverride(address) { FontAssetId = Guid.Empty });
            Assert.True(JsonSerializer.Deserialize<CompositionOverride>(legacy)!.Empty);
            var catalog = new LibraryCatalog(folder.FullName);
            var template = catalog.OpenTimelineTemplate(catalog.SaveTemplate("Heading", package));
            var target = ProjectCreationService.Create(folder.FullName, ProjectDocument.CreateDefault("Target"));
            var created = template.CreateTimeline(target);
            var imported = ProjectStore.Open(created.Path).Document;
            var copied = imported.Sequence.Tracks[0].Clips[0];
            var updated = CompositionGraph.Resolve(imported, copied);
            var field = Assert.Single(CompositionProperties.Fields(updated), f => f.ProjectFont);
            var resource = Assert.Single(imported.Resources, r => r.Id == field.AssetId);
            Assert.NotEqual(font.Id, field.AssetId);
            Assert.Equal(resource.Id, field.AssetId);
            Assert.Equal(field.Address, Assert.Single(updated.Sequence.Parameters).Address);
            Assert.Equal(field.Address, Assert.Single(copied.PropertyOverrides).Address);
            Assert.Equal("test font", File.ReadAllText(Path.Combine(created.DirectoryPath, resource.Path)));
            var restored = CompositionProperties.Change(copied, field.Address, p => p.InheritValue());
            Assert.Null(CompositionProperties.Local(restored, field.Address));
            Assert.Equal(DefaultFonts.SansId, Assert.Single(
                CompositionProperties.Fields(CompositionGraph.Resolve(imported, restored)), f => f.ProjectFont).AssetId);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void MaterialTextureAcceptsVideoAndReflectedFieldsSupersedeObsoleteStoredTypes()
    {
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/cover.png");
        var movie = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/loop.mp4");
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Textures = new() { ["slope"] = image.Id }, Values = new() { ["still"] = [.5f], ["old"] = [.3f] }
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(material.Id) { Textures = new() { ["slope"] = image.Id } },
            Parameters = new() { ["still"] = .8, ["scale"] = .2 }
        };
        var layer = new Clip(Guid.NewGuid(), "Image", ClipKind.Image, 0, 2) { AssetId = image.Id, Effects = [effect] };
        var card = Timeline("Card", layer);
        var instance = Instance(card);
        var doc = Project(Timeline("Show", instance), card) with
        {
            Assets = [image, movie], Resources = [new(material.Id, "Assets/Card.nvmat", JsonSerializer.Serialize(material))]
        };
        var source = CompositionGraph.Resolve(doc, instance);
        var before = CompositionProperties.Fields(source, _ => null).Where(f => f.Address.Target.ObjectId == effect.Id);
        Assert.Contains(before, f => f.Address.Target.Property == "old");
        Assert.DoesNotContain(CompositionProperties.Fields(source, _ => []), f => f.Address.Target.ObjectId == effect.Id);
        var fields = CompositionProperties.Fields(source, _ =>
            [("slope", "Gain", .75), ("still", "Texture", null), ("scale", "Scale", new PropertyValue(1, 2))]).ToArray();
        var editable = fields.Where(f => f.Address.Target.ObjectId == effect.Id).ToDictionary(f => f.Address.Target.Property);
        Assert.Equal(3, editable.Count);
        Assert.Equal(.75, editable["slope"].Value!.Value.X);
        Assert.Equal(new PropertyValue(1, 2), editable["scale"].Value);
        var slot = editable["still"];
        Assert.True(slot.Accepts(AssetKind.Image));
        Assert.True(slot.Accepts(AssetKind.Video));
        Assert.False(slot.Accepts(AssetKind.Audio));
        Assert.False(fields.Single(f => f.Address.Target.Property == nameof(Clip.AssetId)).Accepts(AssetKind.Video));
        var changed = CompositionProperties.Change(instance, slot.Address, p => p with { AssetId = movie.Id });
        var result = CompositionGraph.Resolve(doc, changed);
        Assert.Equal(movie.Id, result.Sequence.Tracks[0].Clips[0].Effects[0].Material!.Textures["still"]);
    }

    [Fact]
    public void RenamingAndReopeningPreserveTwoNestedPathsToTheSameText()
    {
        var text = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("Default") };
        var leaf = Timeline("Leaf", text);
        var first = Instance(leaf);
        var second = Instance(leaf) with { Start = 2 };
        var child = Timeline("Title card", first, second);
        var address = new CompositionAddress(new(text.Id, "Content"), second.Id);
        var visible = CompositionProperties.Expose(child.Sequence, address, "Track");
        var renamed = CompositionProperties.Expose(visible, address, "Song");
        Assert.Equal(Assert.Single(visible.Parameters).Id, Assert.Single(renamed.Parameters).Id);
        child = child with { Sequence = renamed };
        var local = CompositionProperties.Change(Instance(child), address, edit => edit with { Text = "One" });
        var other = CompositionProperties.Change(Instance(child), address, edit => edit with { Text = "Two" }) with { Start = 4 };
        var document = Project(Timeline("Show", local, other), child, leaf);
        var root = Directory.CreateTempSubdirectory("nv-parameters-");
        try
        {
            var file = ProjectCreationService.Create(root.FullName, document);
            var loaded = ProjectStore.Open(file.Path).Document;
            var instances = loaded.Sequence.Tracks[0].Clips;
            var a = CompositionGraph.Resolve(loaded, instances[0]);
            var b = CompositionGraph.Resolve(loaded, instances[1]);
            var parameter = Assert.Single(a.Sequence.Parameters);
            Assert.Equal(address, parameter.Address);
            Assert.Equal("Song", parameter.Name);
            Assert.Equal("One", Assert.Single(CompositionProperties.Fields(a, filter: [address])).Text);
            Assert.Equal("Two", Assert.Single(CompositionProperties.Fields(b, filter: [address])).Text);
            var untouched = new CompositionAddress(address.Target, first.Id);
            Assert.Equal("Default", Assert.Single(CompositionProperties.Fields(a, filter: [untouched])).Text);
            Assert.Equal("Default", CompositionProperties.Context(CompositionGraph.Resolve(loaded, Instance(child)), address)
                .Sequence.Tracks[0].Clips[0].Text!.Content);
            var reset = CompositionProperties.Change(instances[0], address, edit => edit.InheritValue());
            Assert.Empty(reset.PropertyOverrides);
            Assert.Equal("Default", Assert.Single(CompositionProperties.Fields(CompositionGraph.Resolve(loaded, reset), filter: [address])).Text);
            Assert.Empty(CompositionProperties.Expose(renamed, address, "").Parameters);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void CurveOffsetDriverAndManualValueCanFollowTheSourceIndependently()
    {
        var original = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Value = new(10, 20) };
        var source = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2)
        {
            Text = new("Example"), Transform = new() { Position = new(960, 540) },
            Drivers = new() { ["Position"] = [original] },
            Curves = [new("Position", [new(0, new Vector2(960, 540)), new(1, new Vector2(960, 600))])]
        };
        var item = Timeline("Heading", source);
        var address = new CompositionAddress(new(source.Id, "Position"));
        var instance = CompositionProperties.Change(Instance(item), address, edit => edit with
        {
            Value = new(960, 516), Offset = new(0, -24), Keys = [], Drivers = []
        });
        var doc = Project(Timeline("Show", instance), item);
        Clip Read() => CompositionGraph.Resolve(doc, instance).Sequence.Tracks[0].Clips[0];
        Assert.Equal(new Vector2(960, 516), Read().Transform.Position);
        Assert.Empty(Read().Curves);
        Assert.Equal(new PropertyValue(0, -24), Assert.Single(Read().Drivers["Position"]).Value);
        instance = CompositionProperties.Change(instance, address, p => p.InheritDrivers());
        Assert.Equal(original, Read().Drivers["Position"][0]);
        instance = CompositionProperties.Change(instance, address, p => p with { Keys = null });
        Assert.Equal(600, Assert.Single(Read().Curves).EvaluateVector(1).Y);
        instance = CompositionProperties.Change(instance, address, p => p.InheritValue());
        Assert.Equal(source.Transform.Position, Read().Transform.Position);
        Assert.Equal(2, Read().Drivers["Position"].Length);
        instance = CompositionProperties.Change(instance, address, p => p with { Offset = null });
        Assert.Empty(instance.PropertyOverrides);
        Assert.Same(source, Read());
        Assert.Throws<InvalidDataException>(() => CompositionProperties.Change(instance, address,
            p => p with { Keys = [new(1, 1), new(0, 2)] }));
    }

    [Fact]
    public void EditingInheritedStepsAndAppendingLocalStepsPreservesNewSourceDriversUntilExplicitReorder()
    {
        var a = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Value = .1 };
        var b = new PropertyDriver(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 };
        var c = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Value = .7 };
        var local = new PropertyDriver(Guid.NewGuid(), DriverOperation.Clamp);
        var entry = new CompositionOverride(new(new(Guid.NewGuid(), "Opacity")));
        var edit = CompositionProperties.ChangeDrivers(entry, [a, b], [a with { Value = .3 }, local]);
        Assert.Null(edit.Drivers);
        var merged = CompositionProperties.Drivers([a, b, c], edit);
        Assert.Equal([a.Id, c.Id, local.Id], merged.Select(d => d.Id));
        Assert.Equal(.3, merged[0].Value.X);
        Assert.Throws<InvalidOperationException>(() => CompositionProperties.ChangeDrivers(edit, [a, b, c], [local, c, a]));
        var reordered = CompositionProperties.ChangeDrivers(edit, [a, b, c], [local, c, a], true);
        Assert.Equal([local, c, a], CompositionProperties.Drivers([a, b], reordered));
        Assert.True(reordered.InheritDrivers().Empty);
    }

    [Fact]
    public void ShapeTypographyAndMaterialUseTheSameAddressAndTheMaterialInstanceTakesPriority()
    {
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid()) { Values = new() { ["amount"] = [.3f] } };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(material.Id), Parameters = new() { ["amount"] = .5 }
        };
        var text = new Clip(Guid.NewGuid(), "A", ClipKind.Text, 0, 1) { Text = new("One") };
        var shape = new Clip(Guid.NewGuid(), "B", ClipKind.Shape, 1, 1) { Shape = new(), Effects = [effect] };
        var child = Timeline("Card", text, shape);
        var instance = Instance(child);
        var document = Project(Timeline("Show", instance), child) with
        {
            Resources = [new(material.Id, "Assets/Grade.nvmat", JsonSerializer.Serialize(material))]
        };
        var fields = CompositionProperties.Fields(CompositionGraph.Resolve(document, instance)).ToDictionary(f => f.Address);
        var key = new CompositionAddress(new(effect.Id, "amount"));
        Assert.Equal(.5, fields[key].Value!.Value.X);
        instance = CompositionProperties.Change(instance, key, p => p with { Value = .8 });
        instance = CompositionProperties.Change(instance, new(new(text.Id, "Bold")), p => p with { Value = 1 });
        instance = CompositionProperties.Change(instance, new(new(text.Id, "FontSize")), p => p with { Value = 100 });
        instance = CompositionProperties.Change(instance, new(new(shape.Id, "StrokeWidth")), p => p with { Value = 7 });
        instance = CompositionProperties.Change(instance, new(new(shape.Id, "Fill")), p => p with { Value = 0xFF001122u });
        var resolved = CompositionGraph.Resolve(document, instance);
        var clips = resolved.Sequence.Tracks[0].Clips;
        Assert.True(clips[0].Text!.Bold);
        Assert.Equal(100, clips[0].Text!.FontSize);
        Assert.Equal(7, clips[1].Shape!.StrokeWidth);
        Assert.Equal(0xFF001122u, clips[1].Shape!.Fill);
        Assert.Equal(.8, clips[1].Effects[0].Parameters["amount"]);
        Assert.Equal(.5, effect.Parameters["amount"]);
        Assert.False(text.Text!.Bold);
    }

    [Fact]
    public void IndependentCopyRemapsGraphPortsDriverEditsAndNestedTargetsWhileLinkedCopyKeepsThem()
    {
        var node = new VisualNode(Guid.NewGuid(), "EffectInput", "Level", 0, 0)
        {
            Ports = [new("number", "Level", "Number", true) { DefaultValue = .3 }]
        };
        var graph = new GraphAsset(Guid.NewGuid(), "Effect", new([node], []));
        var prop = node.Id.ToString("N");
        var layer = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("source") };
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Add) { Source = new(layer.Id, "Opacity") };
        var effect = new EffectInstance(Guid.NewGuid(), graph.Id) { Drivers = new() { [prop] = [driver] } };
        var child = Timeline("Card", layer with { Effects = [effect] });
        var address = new CompositionAddress(new(effect.Id, prop));
        var instance = CompositionProperties.Change(Instance(child), address, p => p with
        {
            Value = .6, Keys = [new(0, .4)], EditedDrivers = [driver with { Enabled = false }]
        });
        var root = Timeline("Show", instance);
        var path = new CompositionAddress(address.Target, instance.Id);
        root = root with { Sequence = CompositionProperties.Expose(root.Sequence, path, "Loudness") };
        var project = Project(root, child) with { Graphs = [graph] };
        var copy = TimelineFiles.Create(project, "Copy", root.Id);
        var target = copy.Sequence.Tracks[0].Clips[0];
        var field = Assert.Single(target.PropertyOverrides);
        var snapshot = CompositionGraph.Resolve(copy, target);
        var copiedLayer = snapshot.Sequence.Tracks[0].Clips[0];
        var copiedEffect = copiedLayer.Effects[0];
        var mapped = copy.Graphs.Single(g => g.Id == copiedEffect.GraphId).Graph.Nodes[0].Id.ToString("N");
        Assert.NotEqual(prop, mapped);
        Assert.NotEqual(effect.Id, copiedEffect.Id);
        Assert.Equal(new PropertyReference(copiedEffect.Id, mapped), field.Address.Target);
        Assert.Equal(new CompositionAddress(field.Address.Target, target.Id), Assert.Single(copy.Sequence.Parameters).Address);
        Assert.Equal(.6, copiedEffect.Parameters[mapped]);
        var step = Assert.Single(copiedEffect.Drivers[mapped]);
        Assert.NotEqual(driver.Id, step.Id);
        Assert.False(step.Enabled);
        Assert.Equal(copiedLayer.Id, step.Source!.Value.ObjectId);
        var linked = TimelineFiles.Create(project, "Linked", root.Id, linked: true);
        var reference = linked.Sequence.Tracks[0].Clips[0];
        var same = Assert.Single(reference.PropertyOverrides);
        Assert.Equal(address, same.Address);
        Assert.NotSame(instance.PropertyOverrides[0].Keys, same.Keys);
        Assert.Equal(driver.Id, Assert.Single(same.EditedDrivers).Id);
        Assert.Equal(new CompositionAddress(address.Target, reference.Id), Assert.Single(linked.Sequence.Parameters).Address);
    }

    [Fact]
    public void TemplateImportsPublishedArtworkWithoutInheritingTheRecipientsAudioParameter()
    {
        var folder = Directory.CreateTempSubdirectory("nv-template-properties-");
        try
        {
            var library = new LibraryCatalog(folder.FullName);
            var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("Template") };
            var child = Timeline("Card", title);
            var inner = new CompositionAddress(new(title.Id, "FontSize"));
            child = child with { Sequence = CompositionProperties.Expose(child.Sequence, inner, "Size") };
            var instance = CompositionProperties.Change(Instance(child), inner, x => x with { Value = 96 });
            var root = Timeline("Intro", instance);
            var path = new CompositionAddress(inner.Target, instance.Id);
            root = root with { Sequence = CompositionProperties.Expose(root.Sequence, path, "Title size") };
            var package = ProjectCreationService.Create(folder.FullName, Project(root, child));
            var entry = library.SaveTemplate("Pack", package);
            var target = ProjectCreationService.Create(folder.FullName, ProjectDocument.CreateDefault("Target"));
            var audio = Path.Combine(folder.FullName, "music.wav");
            File.WriteAllText(audio, "fixture");
            target = AssetCatalog.Import(target, audio);
            var sound = new Clip(Guid.NewGuid(), "Track", ClipKind.Audio, 0, 3) { AssetId = target.Document.Assets.Single().Id };
            var sequence = CompositionProperties.Expose(Timeline("Track", sound).Sequence, new(new(sound.Id, "Volume")), "Mix");
            var template = library.OpenTimelineTemplate(entry);
            var created = template.CreateTimeline(target with { Document = target.Document with { Sequence = sequence } });
            var imported = ProjectStore.Open(created.Path).Document;
            var inserted = imported.Sequence.Tracks[0].Clips[0];
            var card = CompositionGraph.Resolve(imported, inserted);
            var copied = card.Sequence.Tracks[0].Clips[0];
            Assert.NotEqual(title.Id, copied.Id);
            Assert.Equal(96, copied.Text!.FontSize);
            var parameter = Assert.Single(card.Sequence.Parameters);
            Assert.Equal(new CompositionAddress(new(copied.Id, "FontSize")), parameter.Address);
            Assert.Equal(new CompositionAddress(parameter.Address.Target, inserted.Id),
                imported.Sequence.Parameters.Single(p => p.Name == "Title size").Address);
            Assert.Single(imported.Sequence.Tracks);
            Assert.Single(imported.Sequence.Parameters);
            var original = TimelineFiles.Select(imported, target.Document.TimelineId);
            Assert.Equal(sound.Id, Assert.Single(original.Sequence.Parameters).Address.Target.ObjectId);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void KeyTimeIncludesEachNestedTrimRangeAndRateOnce()
    {
        var target = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 4, 3) { Text = new("Title") };
        var leaf = Timeline("Leaf", target) with { Range = new(1, 7) };
        var nested = Instance(leaf) with { Start = 1, SourceIn = 1, Speed = .5, Duration = 10 };
        var middle = Timeline("Card", nested) with { Range = new(2, 11) };
        var outer = Instance(middle) with { Start = 3, SourceIn = 1, Speed = 2, Duration = 4 };
        var document = Project(Timeline("Show", outer), middle, leaf);
        var clock = new CompositionClock(document, outer, new(new(target.Id, "Position"), nested.Id));
        // t=5 maps to 7 in the middle composition, then to 5 in the leaf and 1 in the title clip.
        Assert.Equal(5, clock.Timeline(5));
        Assert.Equal(1, clock.Local(5));
        Assert.Equal(0, clock.Local(0));
        Assert.Equal(3, clock.Local(20));
    }

    private static Clip Instance(TimelineDocument child) => new(Guid.NewGuid(), child.Name, ClipKind.Composition, 0, 2)
    {
        CompositionId = child.Id
    };

    private static TimelineDocument Timeline(string name, params Clip[] clips) =>
        new(Guid.NewGuid(), name, "", 1280, 720, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = clips }] }
        };

    private static ProjectDocument Project(TimelineDocument root, params TimelineDocument[] children) =>
        ProjectDocument.CreateDefault(root.Name) with
        {
            TimelineId = root.Id, TimelineName = root.Name, Timelines = [root, .. children], Sequence = root.Sequence
        };
}
