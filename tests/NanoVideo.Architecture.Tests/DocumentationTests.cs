using System.Text.Json;
using System.Text.RegularExpressions;

namespace NanoVideo.Architecture.Tests;

public sealed class DocumentationTests
{
    private const string CHINESE_SUFFIX = ".zh-CN.md";
    private static readonly string root = FindRoot();
    private static readonly Regex fences = new(@"(?ms)^```[^\n]*\n.*?^```[ \t]*$");
    private static readonly Regex links = new(@"\]\((?<target>[^)\n]+)\)|(?:href|src)=""(?<target>[^""]+)""");
    private static readonly Regex sourcePaths = new(@"`((?:src|tests|native|scripts|docs|templates|node-groups|presets)/[^`\s]+)`");

    [Fact]
    public void DocumentsHaveReciprocalLanguageLinksAndTheSameExamples()
    {
        var documents = Documents().Where(IsGuide).ToDictionary(path => path, Read);
        Assert.Contains(Path.Combine(root, "README.md"), documents.Keys);
        foreach (var (path, text) in documents)
        {
            var alternate = Alternate(path);
            Assert.True(documents.TryGetValue(alternate, out var translation), $"Missing translation: {Relative(alternate)}");
            var prose = fences.Replace(text, "");
            Assert.True(links.Matches(prose).Any(link => link.Groups["target"].Value == Path.GetFileName(alternate)),
                $"Missing language switch in {Relative(path)}.");
            Assert.DoesNotContain("```", prose);
            if (IsChinese(path))
            {
                Assert.Matches(@"[\u4E00-\u9FFF]", prose.Replace("简体中文", ""));
                continue;
            }

            Assert.Matches(@"[A-Za-z]+ [A-Za-z]+", prose);
            Assert.True(LinkedFiles(prose, path).SetEquals(LinkedFiles(fences.Replace(translation, ""), alternate)),
                $"Translated links refer to different files in {Relative(path)}.");

            // Inspector examples are compiled and executed by the scripting tests. Check all examples for translation drift.
            Assert.True(fences.Matches(text).Select(m => m.Value).SequenceEqual(fences.Matches(translation).Select(m => m.Value)),
                $"Code examples differ between {Relative(path)} and {Relative(alternate)}.");
        }
    }

    [Fact]
    public void PublishedJsonExamplesParse()
    {
        foreach (var path in Documents().Where(IsGuide).Where(path => !IsChinese(path)))
        {
            foreach (Match block in fences.Matches(Read(path)))
            {
                const string JSON = "```json\n";
                if (!block.Value.StartsWith(JSON, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    using var example = JsonDocument.Parse(block.Value[JSON.Length..^3]);
                }
                catch (JsonException error)
                {
                    Assert.Fail($"Invalid JSON example in {Relative(path)} at offset {block.Index}: {error.Message}");
                }
            }
        }
    }

    [Fact]
    public void LocalLinksUseTheCurrentLanguageAndResolveToExistingFilesAndHeadings()
    {
        foreach (var path in Documents())
        {
            var prose = fences.Replace(Read(path), "");
            foreach (Match link in links.Matches(prose))
            {
                var destination = link.Groups["target"].Value;
                if (Uri.TryCreate(destination, UriKind.Absolute, out var uri) && !uri.IsFile)
                {
                    continue;
                }

                var parts = destination.Split('#', 2);
                var target = parts[0].Length == 0 ? path :
                    Path.GetFullPath(Uri.UnescapeDataString(parts[0]), Path.GetDirectoryName(path)!);
                var message = $"{Relative(path)} → {destination}";
                Assert.True(!Relative(target).StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                    Path.Exists(target), $"Broken link: {message}");
                if (Path.GetExtension(target) != ".md")
                {
                    continue;
                }
                if (IsGuide(path) && IsGuide(target) && target != Alternate(path))
                {
                    Assert.True(IsChinese(path) == IsChinese(target), $"Link changes language: {message}");
                }
                if (parts.Length == 2)
                {
                    Assert.True(Anchors(target).Contains(Uri.UnescapeDataString(parts[1])), $"Missing anchor: {message}");
                }
            }

            foreach (Match mention in sourcePaths.Matches(prose))
            {
                var relative = mention.Groups[1].Value;
                var source = Path.Combine(root, relative);
                var folder = Path.GetDirectoryName(source)!;
                var exists = relative.Contains('*') ? Directory.Exists(folder) &&
                    Directory.EnumerateFileSystemEntries(folder, Path.GetFileName(source)).Any() : Path.Exists(source);
                Assert.True(exists, $"Missing repository path in {Relative(path)}: {relative}");
            }
        }
    }

    private static HashSet<string> LinkedFiles(string prose, string path) =>
        links.Matches(prose)
            .Select(link => link.Groups["target"].Value.Split('#')[0])
            .Where(target => target.Length > 0 && target != Path.GetFileName(path) && target != Path.GetFileName(Alternate(path)))
            .Select(target => IsChinese(target) ? Alternate(target) : target)
            .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Anchors(string path)
    {
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        var prose = fences.Replace(Read(path), "");
        foreach (Match heading in Regex.Matches(prose, @"(?m)^#{1,6} +(.+)$"))
        {
            var title = heading.Groups[1].Value.Trim().ToLowerInvariant();
            var slug = Regex.Replace(title, @"[^\p{L}\p{M}\p{N}_ -]", "").Replace(' ', '-');
            var candidate = slug;
            var count = 0;
            while (!anchors.Add(candidate))
            {
                candidate = $"{slug}-{++count}";
            }
        }
        return anchors;
    }

    private static bool IsGuide(string path) => Path.GetFileName(path) is not ("AGENTS.md" or "SKILL.md");

    private static bool IsChinese(string path) => path.EndsWith(CHINESE_SUFFIX, StringComparison.Ordinal);

    private static string Alternate(string path) => IsChinese(path)
        ? path[..^CHINESE_SUFFIX.Length] + ".md"
        : Path.ChangeExtension(path, CHINESE_SUFFIX);

    private static string Read(string path) => File.ReadAllText(path).ReplaceLineEndings("\n");

    private static string Relative(string path) => Path.GetRelativePath(root, path);

    private static IEnumerable<string> Documents()
    {
        // Scan source directories only. Local projects, SDKs and published bundles can contain unrelated Markdown.
        string[] trees = ["docs", "templates", "node-groups", "presets", "src", "tests", "native", "scripts"];
        return Directory.EnumerateFiles(root, "*.md").Concat(trees.SelectMany(name => SourceFiles(Path.Combine(root, name))));
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        var children = Directory.EnumerateDirectories(directory)
            .Where(path => Path.GetFileName(path) is not ("obj" or "bin") && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint));
        return Directory.EnumerateFiles(directory, "*.md").Concat(children.SelectMany(SourceFiles));
    }

    private static string FindRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "NanoVideo.sln")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException($"NanoVideo.sln not found above {AppContext.BaseDirectory}.");
    }
}
