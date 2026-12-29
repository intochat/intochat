using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IntoChat.Sdk.UI;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class ZeroEmojiInScreenTreesFacts
{
    [Fact]
    public void ScreenSourceFilesContainZeroRawUnicodeEmojiTofu()
    {
        var root = ArchitectureSourceScanner.FindRepoRoot();
        var violations = new List<string>();

        foreach (var file in ArchitectureSourceScanner.EnumerateHandwrittenCs(root, "sdk", "software"))
        {
            var text = File.ReadAllText(file);
            if (!text.Contains(": Screen<", StringComparison.Ordinal))
            {
                continue;
            }

            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (ViewValidation.TryFindEmojiTofu(lines[i], out var offending))
                {
                    violations.Add($"{Path.GetRelativePath(root, file)}:{i + 1} U+{offending.Value:X4} ('{offending}')");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Raw Unicode emoji tofu found in Screen<TState> source files (use Lucide vector icons or BrandIcon instead):\n"
            + string.Join('\n', violations));
    }

    [Fact]
    public void UiNodePolymorphicTypesHaveFullFlutterParserParity()
    {
        var derived = typeof(Node)
            .GetCustomAttributes<JsonDerivedTypeAttribute>(inherit: false)
            .ToArray();

        Assert.True(derived.Length >= 75, $"Expected at least 75 polymorphic Node types, found {derived.Length}.");
        var discriminators = derived.Select(static a => a.TypeDiscriminator?.ToString() ?? string.Empty).ToArray();
        Assert.Equal(derived.Length, discriminators.Distinct(StringComparer.Ordinal).Count());
        Assert.All(discriminators, static d => Assert.False(string.IsNullOrWhiteSpace(d)));

        var root = ArchitectureSourceScanner.FindRepoRoot();
        var parserDir = Path.Combine(root, "ui", "lib", "wire", "parsers");
        Assert.True(Directory.Exists(parserDir), $"Expected Flutter UI parser directory at {parserDir}.");
        var parserFiles = Directory.GetFiles(parserDir, "*.dart", SearchOption.AllDirectories);
        Assert.True(parserFiles.Length >= 3, $"Expected at least 3 Flutter UI parser files in {parserDir}, found {parserFiles.Length}.");

        var dartKinds = new HashSet<string>(StringComparer.Ordinal);
        var caseRegex = new Regex(@"'([a-zA-Z0-9_]+)'\s*=>\s*[A-Z][a-zA-Z0-9_]*UiNode\(", RegexOptions.Compiled);
        foreach (var path in parserFiles)
        {
            Assert.True(File.Exists(path), $"Expected Flutter UI parser file at {path}.");
            var content = File.ReadAllText(path);
            foreach (Match match in caseRegex.Matches(content))
            {
                dartKinds.Add(match.Groups[1].Value);
            }
        }

        var csharpKinds = new HashSet<string>(discriminators, StringComparer.Ordinal);
        var missingInDart = csharpKinds.Except(dartKinds).OrderBy(static k => k, StringComparer.Ordinal).ToArray();
        var missingInCSharp = dartKinds.Except(csharpKinds).OrderBy(static k => k, StringComparer.Ordinal).ToArray();

        Assert.True(
            missingInDart.Length == 0 && missingInCSharp.Length == 0,
            $"C# Node discriminators and Flutter parser cases diverged.\n"
            + $"Missing in Dart: [{string.Join(", ", missingInDart)}]\n"
            + $"Missing in C#: [{string.Join(", ", missingInCSharp)}]");
    }
}
