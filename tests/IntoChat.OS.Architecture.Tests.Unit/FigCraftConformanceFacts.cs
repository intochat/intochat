using System.Text;
using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;

namespace IntoChat.OS.Architecture.Tests.Unit;

/// <summary>
/// Pure, single-repository design-system conformance guard:
/// 1. Verifies <c>ui/lib/src/generated/figcraft_tokens.g.dart</c> exists and exposes the canonical FigCraft collections.
/// 2. Verifies all 25 <see cref="DesignComponentAttribute"/> contracts on <see cref="Kit"/>, <see cref="ScreenControlKit"/>,
///    and <c>DigitalBrain.UI</c> deterministically match <c>ui/lib/src/generated/figcraft.connect.json</c> (same pattern as
///    <see cref="DartNodeModelsFacts"/> and <see cref="ShowcaseCatalogFacts"/>).
/// 3. Verifies <c>ui/test/generated/figcraft_connect_symbols_test.dart</c> matches the discovered Flutter symbols so the
///    Dart compiler enforces public <c>intochat_os_ui.dart</c> barrel exports with zero regex scraping or <c>../design</c> coupling.
/// </summary>
public sealed class FigCraftConformanceFacts
{
    private static readonly string TokensTarget = Repository.UiGenerated("figcraft_tokens.g.dart");
    private static readonly string ConnectTarget = Repository.UiGenerated("figcraft.connect.json");
    private static readonly string DartSymbolsTestTarget = Path.Combine(Repository.UiRoot, "test", "generated", "figcraft_connect_symbols_test.dart");

    internal static IReadOnlyList<DesignComponentBinding> DiscoverAllBindings() =>
        DesignComponentCatalog.Discover(
            typeof(Kit),
            typeof(ScreenControlKit),
            typeof(Badge),
            typeof(Toast));

    internal static string GenerateDartSymbolsTest(IReadOnlyList<DesignComponentBinding> bindings)
    {
        var distinctSymbols = bindings
            .Select(static b => b.FlutterSymbol)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var sb = new StringBuilder();
        sb.Append("// This is a generated file - do not edit.\n");
        sb.Append("//\n");
        sb.Append("// Generated from [DesignComponent] bindings by FigCraftConformanceFacts (IntoChat.OS.Architecture.Tests.Unit).\n\n");
        sb.Append("import 'package:flutter_test/flutter_test.dart';\n");
        sb.Append("import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';\n\n");
        sb.Append("const List<Type> kFigCraftConnectedWidgets = [\n");
        foreach (var symbol in distinctSymbols)
        {
            sb.Append($"  {symbol},\n");
        }
        sb.Append("];\n\n");
        sb.Append("void main() {\n");
        sb.Append($"  test('all {bindings.Count} FigCraft [DesignComponent] bindings resolve to public Flutter barrel types', () {{\n");
        sb.Append($"    expect(kFigCraftConnectedWidgets, hasLength({distinctSymbols.Length}));\n");
        sb.Append("  });\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    [Fact]
    public void FigCraftTokensGeneratedFileDeclaresAllRequiredCollections()
    {
        Assert.True(File.Exists(TokensTarget), $"Missing generated tokens file: {TokensTarget}");
        var content = File.ReadAllText(TokensTarget);
        Assert.Contains("abstract final class IcFoundation", content, StringComparison.Ordinal);
        Assert.Contains("abstract final class IcSemantic", content, StringComparison.Ordinal);
        Assert.Contains("abstract final class IcSemanticWarmPaperDark", content, StringComparison.Ordinal);
        Assert.Contains("abstract final class IcDensity", content, StringComparison.Ordinal);
        Assert.Contains("abstract final class IcDensityComfortable", content, StringComparison.Ordinal);
        Assert.Contains("abstract final class IcDensitySpacious", content, StringComparison.Ordinal);
    }

    [Fact]
    public void DesignComponentCatalogHasUniqueNamesAndGeneratesFigCraftConnectManifest()
    {
        var bindings = DiscoverAllBindings();
        Assert.Equal(25, bindings.Count);

        var duplicates = bindings
            .GroupBy(static b => b.Component, StringComparer.Ordinal)
            .Where(static g => g.Count() > 1)
            .Select(static g => g.Key)
            .ToArray();
        Assert.True(duplicates.Length == 0, "Duplicate [DesignComponent] names: " + string.Join(", ", duplicates));

        NodeSchema.AssertGeneratedMatchesOnDisk(ConnectTarget, DesignComponentCatalog.GenerateCodeConnectJson(bindings));
        NodeSchema.AssertGeneratedMatchesOnDisk(DartSymbolsTestTarget, GenerateDartSymbolsTest(bindings));
    }
}
