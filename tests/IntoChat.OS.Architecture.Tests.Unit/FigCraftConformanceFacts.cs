using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;

namespace IntoChat.OS.Architecture.Tests.Unit;

/// <summary>
/// Conformance guard locking byte-identical <c>figcraft_tokens.g.dart</c> parity and verifying that every
/// <c>figcraft.connect.json</c> component entry has valid non-empty Flutter and C# target mappings matching
/// real symbols in the codebase.
/// </summary>
public sealed class FigCraftConformanceFacts
{
    private static readonly Regex CSharpMappingLine = new(
        @"^//\s*C#\s*Kit:\s*(.+)$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex CSharpSymbolCall = new(
        @"(?:ui\.)?(?:new\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*\(",
        RegexOptions.CultureInvariant);

    [Fact]
    public void DesignAndProductionFigCraftTokensRemainByteIdenticalWhenDesignRepoIsPresent()
    {
        var prodTokensPath = Repository.UiGenerated("figcraft_tokens.g.dart");
        Assert.True(File.Exists(prodTokensPath), $"Missing production tokens file: {prodTokensPath}");

        var designDir = Path.GetFullPath(Path.Combine(Repository.Root, "..", "design"));
        var designTokensPath = Path.Combine(designDir, "figcraft_tokens.g.dart");
        if (!Directory.Exists(designDir) || !File.Exists(designTokensPath))
        {
            return;
        }

        var designBytes = File.ReadAllBytes(designTokensPath);
        var prodBytes = File.ReadAllBytes(prodTokensPath);
        Assert.True(
            designBytes.AsSpan().SequenceEqual(prodBytes),
            $"figcraft_tokens.g.dart drifted between '{designTokensPath}' ({designBytes.Length} bytes) and '{prodTokensPath}' ({prodBytes.Length} bytes).");
    }

    [Fact]
    public void EveryFigCraftCodeConnectEntryMapsToRealFlutterAndCSharpSymbols()
    {
        var prodConnectPath = Repository.UiGenerated("figcraft.connect.json");
        Assert.True(File.Exists(prodConnectPath), $"Missing production CodeConnect file: {prodConnectPath}");

        var designConnectPath = Path.GetFullPath(Path.Combine(Repository.Root, "..", "design", "figcraft.connect.json"));
        if (File.Exists(designConnectPath))
        {
            Assert.True(
                File.ReadAllBytes(designConnectPath).AsSpan().SequenceEqual(File.ReadAllBytes(prodConnectPath)),
                $"figcraft.connect.json drifted between '{designConnectPath}' and '{prodConnectPath}'.");
        }

        var knownCSharpSymbols = CollectKnownCSharpUiSymbols();
        using var doc = JsonDocument.Parse(File.ReadAllText(prodConnectPath));
        Assert.True(doc.RootElement.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array);

        var count = 0;
        foreach (var entry in links.EnumerateArray())
        {
            count++;
            var component = entry.GetProperty("component").GetString()?.Trim() ?? string.Empty;
            var importPath = entry.GetProperty("importPath").GetString()?.Trim() ?? string.Empty;
            var flutterSymbol = entry.GetProperty("name").GetString()?.Trim() ?? string.Empty;
            var template = entry.GetProperty("template").GetString()?.Trim() ?? string.Empty;

            Assert.False(string.IsNullOrWhiteSpace(component), "CodeConnect entry has empty component name.");
            Assert.StartsWith("package:intochat_os_flutter_shell/", importPath, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(flutterSymbol), $"Component '{component}' has empty Flutter target name.");
            Assert.False(string.IsNullOrWhiteSpace(template), $"Component '{component}' has empty CodeConnect template.");

            var relDartPath = importPath["package:intochat_os_flutter_shell/".Length..].Replace('/', Path.DirectorySeparatorChar);
            var dartFilePath = Path.Combine(Repository.UiRoot, "lib", relDartPath);
            Assert.True(File.Exists(dartFilePath), $"Component '{component}' points to missing Flutter file '{dartFilePath}'.");

            var dartSource = File.ReadAllText(dartFilePath);
            var dartSymbolDeclared = Regex.IsMatch(
                dartSource,
                $@"(?:class|typedef|enum|mixin)\s+{Regex.Escape(flutterSymbol)}\b",
                RegexOptions.CultureInvariant);
            Assert.True(dartSymbolDeclared, $"Component '{component}' Flutter symbol '{flutterSymbol}' was not found in '{dartFilePath}'.");

            var csLineMatch = CSharpMappingLine.Match(template);
            Assert.True(csLineMatch.Success, $"Component '{component}' template is missing '// C# Kit: ...' mapping.");
            var csLine = csLineMatch.Groups[1].Value.Trim();
            Assert.False(string.IsNullOrWhiteSpace(csLine), $"Component '{component}' has empty C# mapping.");

            var csSymbols = CSharpSymbolCall.Matches(csLine)
                .Select(m => m.Groups[1].Value)
                .ToArray();
            Assert.NotEmpty(csSymbols);

            foreach (var csSymbol in csSymbols)
            {
                Assert.True(
                    knownCSharpSymbols.Contains(csSymbol),
                    $"Component '{component}' C# target '{csSymbol}' does not match any public symbol on Kit, ScreenControlKit, or DigitalBrain.UI.");
            }
        }

        Assert.True(count >= 25, $"Expected at least 25 FigCraft CodeConnect entries, found {count}.");
    }

    private static HashSet<string> CollectKnownCSharpUiSymbols()
    {
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        const BindingFlags publicMembers = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        foreach (var method in typeof(Kit).GetMethods(publicMembers))
        {
            if (!method.IsSpecialName)
            {
                symbols.Add(method.Name);
            }
        }

        foreach (var method in typeof(ScreenControlKit).GetMethods(publicMembers))
        {
            if (!method.IsSpecialName)
            {
                symbols.Add(method.Name);
            }
        }

        foreach (var type in typeof(Node).Assembly.GetExportedTypes())
        {
            if (type.Namespace?.StartsWith("DigitalBrain.UI", StringComparison.Ordinal) == true)
            {
                var tick = type.Name.IndexOf('`', StringComparison.Ordinal);
                symbols.Add(tick > 0 ? type.Name[..tick] : type.Name);
            }
        }

        foreach (var type in typeof(Kit).Assembly.GetExportedTypes())
        {
            var tick = type.Name.IndexOf('`', StringComparison.Ordinal);
            symbols.Add(tick > 0 ? type.Name[..tick] : type.Name);
            if (typeof(KitNode).IsAssignableFrom(type) || type.Name.EndsWith("Builder", StringComparison.Ordinal))
            {
                foreach (var method in type.GetMethods(publicMembers))
                {
                    if (!method.IsSpecialName)
                    {
                        symbols.Add(method.Name);
                    }
                }
            }
        }

        return symbols;
    }
}
