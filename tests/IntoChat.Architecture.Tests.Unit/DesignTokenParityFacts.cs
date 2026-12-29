using System.Text.Json;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>
/// Permanent ratchet locking single-source-of-truth parity across
/// IntoChat.figcraft -> ui/lib/theme/figcraft_tokens.g.dart -> sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs -> SettingChoices.StylePresets.
/// </summary>
public sealed class DesignTokenParityFacts
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate IntoChat.slnx above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void FlutterFigCraftTokensContainAllCanonicalCollectionsAndTwelveModesWithZeroPlaceholders()
    {
        var root = FindRepoRoot();
        var dartPath = Path.Combine(root, "ui", "lib", "theme", "figcraft_tokens.g.dart");
        Assert.True(File.Exists(dartPath), $"Missing {dartPath}");
        var text = File.ReadAllText(dartPath);

        string[] requiredClasses =
        [
            "IcFoundation",
            "IcDensity",
            "IcDensityComfortable",
            "IcDensitySpacious",
            "IcTypography",
            "IcTypographyCompact",
            "IcTypographyComfortable",
            "IcSemantic",
            "IcSemanticWarmInkDark",
            "IcSemanticNordicSlateDark",
            "IcSemanticNordicSlateLight",
            "IcSemanticForestMossDark",
            "IcSemanticForestMossLight",
            "IcSemanticTerracottaLight",
            "IcSemanticTerracottaDark",
            "IcSemanticAmethystDark",
            "IcSemanticAmethystLight",
            "IcSemanticMonochromeLight",
            "IcSemanticMonochromeDark",
        ];

        foreach (var cls in requiredClasses)
        {
            Assert.Contains($"abstract final class {cls} {{", text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Color(0xFF000000)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingChoicesStylePresetsMatchFigCraftDesignTokensOneToOne()
    {
        var settingsPresets = SettingChoices.StylePresetIds
            .OrderBy(static x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var designPresets = DesignTokenPresets.AllPresetIds
            .OrderBy(static x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.Equal(designPresets, settingsPresets);
        Assert.Equal(12, DesignTokenPresets.SemanticModes.Length);
    }

    [Fact]
    public void GeneratedCSharpDesignTokensMatchFigCraftVariablesJson()
    {
        var root = FindRepoRoot();
        var jsonPath = Path.Combine(root, "sdk", "IntoChat.Sdk.UI", "Theme", "figcraft_variables.json");
        Assert.True(File.Exists(jsonPath), $"Missing {jsonPath}");

        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var meta = doc.RootElement.TryGetProperty("meta", out var m) ? m : doc.RootElement;
        var collections = meta.GetProperty("variableCollections");

        var modeNames = new List<string>();
        foreach (var prop in collections.EnumerateObject())
        {
            if (string.Equals(prop.Value.GetProperty("name").GetString(), "IcSemantic", StringComparison.Ordinal))
            {
                foreach (var mode in prop.Value.GetProperty("modes").EnumerateArray())
                {
                    modeNames.Add(mode.GetProperty("name").GetString() ?? string.Empty);
                }
            }
        }

        Assert.Equal(modeNames, DesignTokenPresets.SemanticModes);
    }
}
