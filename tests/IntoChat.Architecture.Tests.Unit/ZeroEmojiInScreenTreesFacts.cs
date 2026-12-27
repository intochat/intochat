using System.Reflection;
using System.Text.Json.Serialization;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Views;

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
    public void UiNodeDeclaresExactly56DistinctPolymorphicTypes()
    {
        var derived = typeof(Node)
            .GetCustomAttributes<JsonDerivedTypeAttribute>(inherit: false)
            .ToArray();

        Assert.Equal(56, derived.Length);
        var discriminators = derived.Select(static a => a.TypeDiscriminator?.ToString() ?? string.Empty).ToArray();
        Assert.Equal(56, discriminators.Distinct(StringComparer.Ordinal).Count());
        Assert.All(discriminators, static d => Assert.False(string.IsNullOrWhiteSpace(d)));
    }
}
