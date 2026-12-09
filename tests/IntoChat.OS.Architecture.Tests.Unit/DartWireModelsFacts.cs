using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter;
using IntoChat.Sdk;
using static IntoChat.OS.Architecture.Tests.Unit.NodeSchema;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Units all the way, for the wire records the shell reads outside a view: the Dart mirrors in ui/lib/src/generated/wire_models.dart
// are generated from these C# records (with toJson, so the client round-trips what the server wrote), and the file on disk must be
// what this generator writes. With INTOCHAT_REGENERATE_DART=1 the fact rewrites it instead; run `dart format` on it afterwards.
// Records of DigitalBrain.UI (AppLaunch) come from node_models.dart; Dart-only getters live in core/models/wire_model_extensions.dart.
public sealed partial class DartWireModelsFacts
{
    private static readonly string Target = Path.Combine(Repository.Root, "ui", "lib", "s" + "rc", "generated", "wire_models.dart");

    // The records the shell reads; everything they hold is generated with them.
    private static readonly Type[] Roots =
    [
        typeof(Presence),
        typeof(Approval),
        typeof(DesktopShellProjection),
        typeof(NotificationItem),
        typeof(ComputeTracePage),
        typeof(BrainEntry),
    ];

    // The Dart names the shell already uses where they differ from the C# name (Cost and AppTile are too generic there).
    private static readonly Dictionary<Type, string> Renamed = new()
    {
        [typeof(AppTile)] = "DesktopAppTile",
        [typeof(NotificationItem)] = "OsNotificationItem",
        [typeof(NotificationPriority)] = "OsNotificationPriority",
        [typeof(Cost)] = "ComputeCost",
    };

    // What the shell reads when the server leaves a member out, where that is neither the C# default nor the type's own.
    private static readonly Dictionary<(Type Record, string Property), DartFallback> Fallbacks = new()
    {
        [(typeof(DesktopShellProjection), nameof(DesktopShellProjection.StylePreset))] = new("'warm-paper'"),
        [(typeof(DesktopShellProjection), nameof(DesktopShellProjection.BarLayout))] = new("'floating-glass'"),
        [(typeof(AppTile), nameof(AppTile.Kind))] = new("'compiled'"),
        [(typeof(AppTile), nameof(AppTile.Launch))] = new("AppLaunch.windowed"),
        [(typeof(NotificationItem), nameof(NotificationItem.SourceApp))] = new("'os'"),
        [(typeof(NotificationItem), nameof(NotificationItem.Priority))] = new("OsNotificationPriority.normal"),
        [(typeof(NotificationItem), nameof(NotificationItem.CreatedUtc))] = new("DateTime.now().toUtc()", IsConst: false),
        [(typeof(ComputeTracePage), nameof(ComputeTracePage.Status))] = new("TraceDetailStatus.detailUnavailable"),
    };

    // The hand-written Dart mirrors still left, each with why it is not generated yet. UI-19b decides their contracts; a class leaves
    // this list when it is generated (or deleted), never by being renamed.
    internal static readonly (string Class, string File, string Reason)[] HandMirrors =
    [
        ("InstalledAppSummary", "domain_models.dart", "UI-19b: reads `name` into id and falls back title to name; no C# record has its shape."),
        ("ComputeSummary", "domain_models.dart", "UI-19b: merges ComputeState and CostSummary members; no single C# record."),
        ("ComputeRow", "domain_models.dart", "UI-19b: merges ComputeRow and CostRow members; no single C# record."),
        ("JournaledSignalView", "domain_models.dart", "UI-19b: mirrors framework SignalView whose payload is PascalCase by design."),
        ("JournalTailSignal", "domain_models.dart", "UI-19b: mirrors the private TailedSignal of JournalTailEndpoints."),
        ("OsNotificationList", "domain_models.dart", "UI-19b: a list response with a client-computed unreadCount; no C# record."),
        ("SceneTransform", "domain_models.dart", "UI-19b: scene data has no C# record (schema-owned)."),
        ("SceneTween", "domain_models.dart", "UI-19b: scene data has no C# record (schema-owned)."),
        ("SceneNode", "domain_models.dart", "UI-19b: scene data has no C# record (schema-owned)."),
        ("SceneCamera", "domain_models.dart", "UI-19b: scene data has no C# record (schema-owned)."),
        ("SceneDefinition", "domain_models.dart", "UI-19b: scene data has no C# record (schema-owned)."),
        ("SceneState", "domain_models.dart", "UI-19b: scene data has no C# record (schema-owned)."),
        ("TreeNode", "domain_models.dart", "UI-19b: behavior-tree data has no C# record (schema-owned)."),
        ("BehaviorTreeDef", "domain_models.dart", "UI-19b: behavior-tree data has no C# record (schema-owned)."),
        ("UiAction", "ui_wire_models.dart", "UI-19b: client-to-server envelopes over endpoint-local request records."),
        ("ActAction", "ui_wire_models.dart", "UI-19b: mirrors AppUiEndpoints.ActRequest, endpoint-local."),
        ("ConfirmationAction", "ui_wire_models.dart", "UI-19b: mirrors ConfirmationEndpoints requests, endpoint-local."),
        ("WebBrowserAction", "ui_wire_models.dart", "UI-19b: mirrors WebBrowserEndpoints requests, endpoint-local."),
        ("WebBrowserConnectAction", "ui_wire_models.dart", "UI-19b: mirrors WebBrowserEndpoints.BrowserConnect, endpoint-local."),
        ("WebBrowserDisconnectAction", "ui_wire_models.dart", "UI-19b: mirrors WebBrowserEndpoints.BrowserDisconnect, endpoint-local."),
        ("WebBrowserUnavailableAction", "ui_wire_models.dart", "UI-19b: mirrors WebBrowserEndpoints.BrowserUnavailable, endpoint-local."),
        ("UiViewRef", "ui_wire_models.dart", "UI-19b: mirrors the shell ViewRef with client equality."),
        ("UiNodePayload", "ui_wire_models.dart", "UI-19b: a union over several ShellUiJsonContext responses."),
        ("PublishedViewPayload", "ui_wire_models.dart", "UI-19b: part of the UiNodePayload union."),
        ("ViewportPayload", "ui_wire_models.dart", "UI-19b: merges Unit/Empty/TargetedViewportResponse."),
        ("WebBrowserPayload", "ui_wire_models.dart", "UI-19b: part of the UiNodePayload union."),
        ("ConnectPayload", "ui_wire_models.dart", "UI-19b: part of the UiNodePayload union."),
        ("ErrorPayload", "ui_wire_models.dart", "UI-19b: part of the UiNodePayload union."),
    ];

    [Fact]
    public void TheDartWireModelsAreGeneratedFromTheCSharpWireRecords()
        => CheckOrRegenerate(Target, Generate(), nameof(TheDartWireModelsAreGeneratedFromTheCSharpWireRecords));

    // No parallel copy: a generated class is declared nowhere else in the shell.
    [Fact]
    public void NoGeneratedWireModelIsAlsoWrittenByHand()
    {
        var generated = Declared(Generate()).ToHashSet(StringComparer.Ordinal);
        var lib = Path.Combine(Repository.Root, "ui", "lib");
        var offenders = Directory.EnumerateFiles(lib, "*.dart", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.Combine("lib", "s" + "rc", "generated"), StringComparison.Ordinal))
            .SelectMany(file => Declared(File.ReadAllText(file)).Where(generated.Contains).Select(name => $"{Path.GetFileName(file)}: {name}"))
            .ToArray();
        Assert.True(offenders.Length == 0, "Generated wire models are also written by hand:\n" + string.Join('\n', offenders));
    }

    // The tracked list stays true: every hand mirror it names is still declared where it says.
    [Fact]
    public void EveryTrackedHandMirrorIsStillDeclaredWhereTheListSays()
    {
        var models = Path.Combine(Repository.Root, "ui", "lib", "s" + "rc", "core", "models");
        var missing = HandMirrors.Where(entry => !Declared(File.ReadAllText(Path.Combine(models, entry.File))).Contains(entry.Class))
            .Select(entry => $"{entry.File}: {entry.Class}").ToArray();
        Assert.True(missing.Length == 0, "HandMirrors names classes that are gone; drop them from the list:\n" + string.Join('\n', missing));
    }

    private static IEnumerable<string> Declared(string source)
        => Declaration().Matches(source).Select(match => match.Groups["name"].Value);

    internal static string Generate()
    {
        var records = new SortedDictionary<string, Type>(StringComparer.Ordinal);
        var enums = new SortedDictionary<string, Type>(StringComparer.Ordinal);
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        void Walk(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (DartModelWriter.ElementOf(type) is { } element) { Walk(element); return; }
            if (DartNodeModelsFacts.IsUiModel(type)) { imported.Add(DartName(type)); return; }
            if (type.IsEnum) { enums.TryAdd(Name(type), type); return; }
            if (!type.IsClass || type == typeof(string)) { return; }
            if (!records.TryAdd(Name(type), type)) { return; }
            foreach (var property in Properties(type)) { Walk(property.PropertyType); }
        }
        foreach (var root in Roots) { Walk(root); }

        var writer = new DartModelWriter { Name = Name, Wire = true, Fallbacks = Fallbacks };
        var dart = new StringBuilder();
        dart.Append("// This is a generated file - do not edit.\n//\n// Generated from the C# wire records by DartWireModelsFacts (IntoChat.OS.Architecture.Tests.Unit).\n\n");
        dart.Append("// ignore_for_file: prefer_const_constructors, unused_element\n\n");
        if (imported.Count > 0) { dart.Append($"import 'node_models.dart' show {string.Join(", ", imported)};\n\n"); }
        dart.Append(writer.Helpers());
        foreach (var (_, type) in enums) { dart.Append(writer.Enum(type)); }
        foreach (var (_, type) in records) { dart.Append(writer.Record(type)); }
        return dart.ToString();
    }

    private static string Name(Type type) => Renamed.TryGetValue(type, out var name) ? name : type.Name;

    [GeneratedRegex(@"^(?:(?:final|sealed|abstract|base|interface)\s+)*(?:class|enum)\s+(?<name>\w+)", RegexOptions.Multiline)]
    private static partial Regex Declaration();
}
