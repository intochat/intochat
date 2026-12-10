using System.Text;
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


    [Fact]
    public void TheDartWireModelsAreGeneratedFromTheCSharpWireRecords()
        => CheckOrRegenerate(Target, Generate(), nameof(TheDartWireModelsAreGeneratedFromTheCSharpWireRecords));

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
}
