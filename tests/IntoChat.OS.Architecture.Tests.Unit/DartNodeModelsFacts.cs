using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DigitalBrain.UI;
using static IntoChat.OS.Architecture.Tests.Unit.NodeSchema;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Units all the way: the client renders DigitalBrain.UI.View as the server serialises it. The Dart node models are generated
// from the C# records here (one sealed class per [JsonDerivedType], plain classes for the records they hold, Dart enums for the
// C# enums), and the file on disk must be what this generator writes. With INTOCHAT_REGENERATE_DART=1 the fact rewrites the
// file instead; run `dart format` on it afterwards (the comparison ignores layout and trailing commas, which dart format owns).
public sealed partial class DartNodeModelsFacts
{
    private static readonly string Target = Path.Combine(Repository.Root, "ui", "lib", "s" + "rc", "generated", "node_models.dart");

    [Fact]
    public void TheDartNodeModelsAreGeneratedFromTheCSharpNodeModel()
    {
        var generated = Generate();
        if (Environment.GetEnvironmentVariable("INTOCHAT_REGENERATE_DART") == "1")
        {
            File.WriteAllText(Target, generated);
            return;
        }
        Assert.True(File.Exists(Target), $"{Target} is missing; run this fact with INTOCHAT_REGENERATE_DART=1, then dart format.");
        Assert.True(Normalize(File.ReadAllText(Target)) == Normalize(generated),
            "node_models.dart differs from the C# node model; run this fact with INTOCHAT_REGENERATE_DART=1, then dart format.");
    }

    [Fact]
    public void EveryDerivedNodeKindIsGenerated()
    {
        var generated = Generate();
        foreach (var (type, kind) in DerivedKinds())
        {
            Assert.Contains($"final class {DartName(type)} extends Node", generated, StringComparison.Ordinal);
            Assert.Contains($"'{kind}' => {DartName(type)}.fromJson(json)", generated, StringComparison.Ordinal);
        }
    }

    // The app view fixtures (views/{app}/*.json) feed the client's app-view goldens: every node they hold must be a kind
    // the generated models know, or the golden shows "This component cannot be displayed.".
    [Fact]
    public void EveryViewFixtureNodeIsAGeneratedKind()
    {
        var known = DerivedKinds().Select(entry => entry.Kind).ToHashSet(StringComparer.Ordinal);
        var slots = DerivedKinds().SelectMany(entry => Properties(entry.Type))
            .Where(property => (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) == typeof(Node) || Element(property.PropertyType) == typeof(Node))
            .Select(JsonName).Append("root").ToHashSet(StringComparer.Ordinal);
        var views = Path.Combine(Repository.Projects["IntoChat.OS.Apps"].Directory, "views");
        var fixtures = Directory.EnumerateFiles(views, "*.json", SearchOption.AllDirectories).ToArray();
        Assert.NotEmpty(fixtures);
        var offenders = new List<string>();
        void Visit(JsonElement element, bool slot, string file)
        {
            if (element.ValueKind == JsonValueKind.Array) { foreach (var item in element.EnumerateArray()) { Visit(item, slot, file); } return; }
            if (element.ValueKind != JsonValueKind.Object) { return; }
            if (slot && (!element.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String || !known.Contains(kind.GetString()!)))
            { offenders.Add($"{Path.GetFileName(file)}: {(element.TryGetProperty("kind", out var k) ? k.ToString() : "(no kind)")}"); }
            foreach (var property in element.EnumerateObject()) { Visit(property.Value, slots.Contains(property.Name), file); }
        }
        foreach (var file in fixtures) { Visit(JsonDocument.Parse(File.ReadAllText(file)).RootElement, false, file); }
        Assert.True(offenders.Count == 0, "View fixtures hold node kinds the generated models do not know:\n" + string.Join('\n', offenders.Distinct()));
    }

    internal static string Normalize(string source)
        => TrailingComma().Replace(Whitespace().Replace(source, ""), "$1");

    // DigitalBrain.UI and its sub-namespaces (DigitalBrain.UI.Controls holds what control neurons draw).
    internal static bool IsUiModel(Type type) => type.Namespace == typeof(Node).Namespace || type.Namespace?.StartsWith(typeof(Node).Namespace + ".", StringComparison.Ordinal) == true;

    internal static string Generate()
    {
        var records = new SortedDictionary<string, Type>(StringComparer.Ordinal);
        var enums = new SortedDictionary<string, Type>(StringComparer.Ordinal);
        void Walk(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsEnum) { enums.TryAdd(type.Name, type); return; }
            if (Element(type) is { } element) { Walk(element); return; }
            if (!IsUiModel(type) || type == typeof(Node) || !type.IsClass) { return; }
            if (!records.TryAdd(DartName(type), type)) { return; }
            foreach (var property in Properties(type)) { Walk(property.PropertyType); }
        }
        Walk(typeof(View));
        foreach (var (type, _) in DerivedKinds()) { Walk(type); }
        // A control's props ride on its slot (NeuronRef.Props as JSON); the client reads them with these models.
        foreach (var props in typeof(DigitalBrain.UI.ControlProps).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false } && type.IsSubclassOf(typeof(DigitalBrain.UI.ControlProps))))
        { Walk(props); }

        var writer = new DartModelWriter { Name = DartName };
        var kinds = DerivedKinds().ToDictionary(entry => entry.Type, entry => entry.Kind);
        var dart = new StringBuilder();
        dart.Append("// This is a generated file - do not edit.\n//\n// Generated from DigitalBrain.UI by DartNodeModelsFacts (IntoChat.OS.Architecture.Tests.Unit).\n\n");
        dart.Append("// ignore_for_file: prefer_const_constructors\n\n");
        dart.Append(writer.Helpers());
        foreach (var (_, type) in enums) { dart.Append(writer.Enum(type)); }

        dart.Append("/// A node of a view, discriminated by `kind`.\nsealed class Node {\n  const Node();\n\n  /// The wire discriminator.\n  String get kind;\n\n");
        dart.Append("  static Node fromJson(Map<String, dynamic> json) => switch (json['kind']) {\n");
        foreach (var (type, kind) in DerivedKinds()) { dart.Append($"    '{kind}' => {DartName(type)}.fromJson(json),\n"); }
        dart.Append("    final kind => UnknownNode(kind is String ? kind : '', json),\n  };\n}\n\n");
        dart.Append("/// A kind this client does not know; the renderer shows it as unsupported.\nfinal class UnknownNode extends Node {\n  const UnknownNode(this.kind, this.json);\n  @override\n  final String kind;\n  final Map<String, dynamic> json;\n}\n\n");

        foreach (var (_, type) in records)
        {
            var isNode = typeof(Node).IsAssignableFrom(type);
            dart.Append(writer.Record(type, isNode ? "Node" : null, isNode && kinds.TryGetValue(type, out var kind) ? kind : null));
        }
        // The chart kinds a live chart draws, from ChartRefusals.Kinds: the client refuses any other kind as the neuron does.
        dart.Append("/// The chart kinds a live chart draws (`ChartRefusals.Kinds`).\n");
        dart.Append($"const liveChartKinds = {{{string.Join(", ", DigitalBrain.UI.ChartRefusals.Kinds.Select(kind => $"'{kind}'"))}}};\n");
        return dart.ToString();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@",([\)\]\}])")]
    private static partial Regex TrailingComma();
}
