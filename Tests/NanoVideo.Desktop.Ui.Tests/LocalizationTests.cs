using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void LocalizedFormatsUseTheSameArgumentCount()
    {
        foreach (var (key, text) in UiLanguage.Packs[0].Strings)
        {
            var count = CompositeFormat.Parse(text).MinimumArgumentCount;
            foreach (var pack in UiLanguage.Packs.Skip(1))
            {
                Assert.True(count == CompositeFormat.Parse(pack.Strings[key]).MinimumArgumentCount,
                    $"{pack.LanguageID} / {key} expects {count} arguments");
            }
        }
    }

    [Theory]
    [InlineData("NanoVideo.Application")]
    [InlineData("NanoVideo.Core")]
    [InlineData("NanoVideo.Desktop")]
    [InlineData("NanoVideo.Export")]
    [InlineData("NanoVideo.Export.Worker")]
    [InlineData("NanoVideo.Graph")]
    [InlineData("NanoVideo.Localization")]
    [InlineData("NanoVideo.Media")]
    [InlineData("NanoVideo.Media.Interop")]
    [InlineData("NanoVideo.Pipeline")]
    [InlineData("NanoVideo.Rendering")]
    [InlineData("NanoVideo.Scripting")]
    [InlineData("NanoVideo.Timeline")]
    public void ProductTextUsesLanguageIds(string module)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "NanoVideo.sln")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("NanoVideo.sln");
        }
        var directory = Path.Combine(root.FullName, "src", module);
        var keys = UiLanguage.Packs[0].Strings;
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(directory, file);
            if (name.Split(Path.DirectorySeparatorChar)[0] is "bin" or "obj")
            {
                continue;
            }
            if (file.EndsWith(".axaml", StringComparison.Ordinal))
            {
                var xml = XDocument.Load(file);
                foreach (var text in xml.Descendants().Attributes().Select(a => a.Value)
                    .Concat(xml.DescendantNodes().OfType<XText>().Select(t => t.Value)))
                {
                    CheckText(name, text);
                    const string PREFIX = "{DynamicResource NV.";
                    if (text.StartsWith(PREFIX, StringComparison.Ordinal) && text.EndsWith('}'))
                    {
                        Assert.True(keys.ContainsKey(text[PREFIX.Length..^1]), $"{name} / {text}");
                    }
                }
            }
            else if (file.EndsWith(".cs", StringComparison.Ordinal))
            {
                var cancellation = TestContext.Current.CancellationToken;
                var source = CSharpSyntaxTree.ParseText(File.ReadAllText(file), cancellationToken: cancellation)
                    .GetRoot(cancellation);
                foreach (var token in source.DescendantTokens())
                {
                    CheckText(name, token.ValueText);
                }
                foreach (var call in source.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    var index = call.Expression.ToString() switch
                    {
                        "UiLanguage.Get" or "UiLanguage.Format" or "UiLanguage.Resource" => 0,
                        "LanguageCatalog.Get" or "LanguageCatalog.Format" or "LanguageCatalog.DefaultText" => 0,
                        "UiLanguage.Bind" => 2,
                        _ => -1
                    };
                    if (index >= 0 && call.ArgumentList.Arguments[index].Expression is LiteralExpressionSyntax literal)
                    {
                        Assert.True(keys.ContainsKey(literal.Token.ValueText), $"{name} / {literal}");
                    }
                }
            }
        }
    }

    private static void CheckText(string file, string text)
    {
        if (text.Any(c => c is >= '\u3400' and <= '\u9fff'))
        {
            Assert.Fail($"Use a localization ID in {file} for {text}");
        }
    }
}
