using System.Text.RegularExpressions;

namespace DigitalBrain.Architecture.Tests.Unit;

public sealed partial class VocabularyWordFacts
{
    [GeneratedRegex(@"\b(ITopologyProfile|LocalProfile|LocalCloudProfile|CloudProfile|Provides|Connectors?)\b|/providers/Microsoft\.", RegexOptions.IgnoreCase)]
    private static partial Regex Allowed();

    [GeneratedRegex(@"\b(connectors?|providers?|presets?|profiles?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Retired();

    [Fact]
    public void Retired_nouns_are_absent()
    {
        var files = Repository.SourceFiles(Repository.SourceRoot, "*.cs")
            .Concat(Repository.SourceFiles(Repository.SourceRoot, "*.md"))
            .Concat(Repository.SourceFiles(Repository.DocsRoot, "*.md"))
            .Concat(File.Exists(Path.Combine(Repository.Root, "README.md")) ? [Path.Combine(Repository.Root, "README.md")] : [])
            .ToList();
        Assert.NotEmpty(files);

        var hits = files.SelectMany(file => File.ReadLines(file).Select((line, index) => (file, index, line)))
            .Where(entry => Retired().IsMatch(Allowed().Replace(entry.line, string.Empty)))
            .Select(entry => $"{Path.GetRelativePath(Repository.Root, entry.file)}:{entry.index + 1}: {entry.line.Trim()}")
            .ToList();

        Assert.True(hits.Count == 0, string.Join(Environment.NewLine, hits));
    }
}

public sealed class FrameworkSourceNamesNoProductFacts
{
    private static readonly string[] AllowedFiles = [];

    [Fact]
    public void FrameworkSourceNamesNoProduct()
    {
        var source = Repository.SourceRoot;
        var files = Repository.SourceFiles(source, "*.cs").ToList();

        var offenders = new List<string>();
        foreach (var path in files.Where(path => !AllowedFiles.Contains(Path.GetFileName(path))))
        {
            var lines = File.ReadAllLines(path);
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index].Contains("intochat", StringComparison.OrdinalIgnoreCase))
                {
                    offenders.Add($"{Path.GetRelativePath(Repository.Root, path)}:{index + 1}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Product names in framework source:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }
}

public sealed class ScriptFacts
{
    private static readonly HashSet<string> ScriptExtensions = new(StringComparer.OrdinalIgnoreCase) { ".sh", ".py", ".ps1", ".pyc" };

    [Fact]
    public void NoScriptFilesExistInRepository()
    {
        var allFiles = Directory.EnumerateFiles(Repository.Root, "*", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar)
                        && !file.EndsWith(Path.DirectorySeparatorChar + ".git", StringComparison.OrdinalIgnoreCase)
                        && !file.Contains(Path.DirectorySeparatorChar + ".nuget" + Path.DirectorySeparatorChar));

        var offenders = allFiles.Where(IsDisallowedScript)
            .Select(file => Path.GetRelativePath(Repository.Root, file).Replace('\\', '/'))
            .ToList();

        Assert.True(offenders.Count == 0, "Script files found in repository:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    private static bool IsDisallowedScript(string file)
    {
        var ext = Path.GetExtension(file);
        if (ScriptExtensions.Contains(ext)) { return true; }
        var relative = Path.GetRelativePath(Repository.Root, file).Replace('\\', '/');
        return relative.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase) && ext.Equals(".cs", StringComparison.OrdinalIgnoreCase);
    }
}
