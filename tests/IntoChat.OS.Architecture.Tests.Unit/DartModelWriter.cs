using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.UI;
using static IntoChat.OS.Architecture.Tests.Unit.NodeSchema;

namespace IntoChat.OS.Architecture.Tests.Unit;

// A client fallback: the Dart value fromJson reads when the server leaves a member out, where it is not the C# default or the
// type's own. Const ones are also the constructor default.
internal sealed record DartFallback(string Dart, bool IsConst = true);

// Writes Dart mirrors of C# records: the shared reader helpers, one Dart enum per C# enum and one final class per record. The node
// models (DartNodeModelsFacts) read only; the wire models (DartWireModelsFacts) set Wire, which adds toJson, long/decimal/DateTimeOffset,
// arrays, optional constructor members, wire-named enums for [JsonConverter(JsonStringEnumConverter)] and client fallbacks.
internal sealed class DartModelWriter
{
    public required Func<Type, string> Name { get; init; }

    public bool Wire { get; init; }

    public IReadOnlyDictionary<(Type Record, string Property), DartFallback> Fallbacks { get; init; }
        = new Dictionary<(Type Record, string Property), DartFallback>();

    internal static Type? ElementOf(Type type) => type.IsArray ? type.GetElementType() : Element(type);

    internal static string FieldName(PropertyInfo property)
    {
        var name = JsonName(property);
        return name is "default" or "switch" or "enum" or "class" ? name + "Value" : name;
    }

    internal string Helpers()
    {
        var dart = new StringBuilder();
        dart.Append("Map<String, dynamic> _map(Object? value) =>\n    value is Map ? Map<String, dynamic>.from(value) : const <String, dynamic>{};\n\n");
        dart.Append("List<Object?> _list(Object? value) => value is List ? value : const [];\n\n");
        dart.Append("String _string(Object? value, [String fallback = '']) =>\n    value is String ? value : fallback;\n\n");
        dart.Append("String? _stringOrNull(Object? value) => value is String ? value : null;\n\n");
        dart.Append("double _double(Object? value, [double fallback = 0]) =>\n    value is num ? value.toDouble() : fallback;\n\n");
        dart.Append("double? _doubleOrNull(Object? value) => value is num ? value.toDouble() : null;\n\n");
        dart.Append("int _int(Object? value, [int fallback = 0]) =>\n    value is num ? value.toInt() : fallback;\n\n");
        dart.Append("int? _intOrNull(Object? value) => value is num ? value.toInt() : null;\n\n");
        dart.Append("bool _bool(Object? value, [bool fallback = false]) =>\n    value is bool ? value : fallback;\n\n");
        dart.Append("bool? _boolOrNull(Object? value) => value is bool ? value : null;\n\n");
        dart.Append("T _enum<T extends Enum>(List<T> values, Object? value) =>\n    _enumOrNull(values, value) ?? values.first;\n\n");
        dart.Append("T? _enumOrNull<T extends Enum>(List<T> values, Object? value) {\n  if (value is num) {\n    final index = value.toInt();\n    return index >= 0 && index < values.length ? values[index] : null;\n  }\n  final name = '$value'.toLowerCase();\n  for (final candidate in values) {\n    if (candidate.name.toLowerCase() == name) {\n      return candidate;\n    }\n  }\n  return null;\n}\n\n");
        if (Wire)
        {
            dart.Append("DateTime? _dateTimeOrNull(Object? value) =>\n    value is String ? DateTime.tryParse(value) : null;\n\n");
            dart.Append("DateTime _dateTime(Object? value) =>\n    _dateTimeOrNull(value) ?? DateTime.fromMillisecondsSinceEpoch(0, isUtc: true);\n\n");
            // System.Text.Json writes a UTC DateTimeOffset as 2026-11-08T09:40:00+00:00, with up to 7 fraction digits and no trailing zeros.
            dart.Append("String? _dateTimeJson(DateTime? value) {\n  if (value == null) {\n    return null;\n  }\n  final utc = value.toUtc();\n");
            dart.Append("  String two(int n) => n.toString().padLeft(2, '0');\n");
            dart.Append("  final fraction = '${(utc.millisecond * 1000 + utc.microsecond).toString().padLeft(6, '0')}0'\n      .replaceFirst(RegExp(r'0+$'), '');\n");
            dart.Append("  return '${utc.year.toString().padLeft(4, '0')}-${two(utc.month)}-${two(utc.day)}'\n      'T${two(utc.hour)}:${two(utc.minute)}:${two(utc.second)}'\n      '${fraction.isEmpty ? '' : '.$fraction'}+00:00';\n}\n\n");
        }
        return dart.ToString();
    }

    // A string-converted C# enum travels by its member names; any other by its number (System.Text.Json's default).
    internal static bool IsWireNamed(Type type) => type.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType is { IsGenericType: true } converter
        && converter.GetGenericTypeDefinition() == typeof(JsonStringEnumConverter<>);

    private static string WireName(Type type, string member)
        => type.GetField(member)!.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? member;

    internal string Enum(Type type)
    {
        var name = Name(type);
        var members = System.Enum.GetNames(type);
        if (!Wire) { return $"enum {name} {{ {string.Join(", ", members.Select(JsonNamingPolicy.CamelCase.ConvertName))} }}\n\n"; }
        var numbers = System.Enum.GetValues(type).Cast<object>().Select(Convert.ToInt64).ToArray();
        if (!numbers.SequenceEqual(Enumerable.Range(0, numbers.Length).Select(index => (long)index)))
        { throw new NotSupportedException($"{type} is not numbered 0..n-1 in order; its Dart mirror reads members by index."); }
        if (!IsWireNamed(type)) { return $"enum {name} {{ {string.Join(", ", members.Select(JsonNamingPolicy.CamelCase.ConvertName))} }}\n\n"; }
        var dart = new StringBuilder($"enum {name} {{\n");
        dart.Append(string.Join(",\n", members.Select(member => $"  {JsonNamingPolicy.CamelCase.ConvertName(member)}('{WireName(type, member)}')")));
        dart.Append($";\n\n  const {name}(this.wire);\n  final String wire;\n\n");
        dart.Append($"  static {name} fromWire(String value) => values.firstWhere(\n    (e) => e.wire == value,\n    orElse: () => throw FormatException('Unknown {name}', value),\n  );\n}}\n\n");
        return dart.ToString();
    }

    internal string DartType(PropertyInfo property) => DartType(property.PropertyType) + (IsNullable(property) ? "?" : "");

    internal string DartType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (ElementOf(type) is { } element) { return $"List<{DartType(element)}>"; }
        if (type == typeof(string)) { return "String"; }
        if (type == typeof(double)) { return "double"; }
        if (type == typeof(int)) { return "int"; }
        if (type == typeof(bool)) { return "bool"; }
        if (type == typeof(JsonElement)) { return "Object"; }
        if (type == typeof(Node)) { return "Node"; }
        if (Wire && type == typeof(long)) { return "int"; }
        if (Wire && type == typeof(decimal)) { return "double"; }
        if (Wire && type == typeof(DateTimeOffset)) { return "DateTime"; }
        if (type.IsEnum || type.IsClass) { return Name(type); }
        throw new NotSupportedException($"No Dart mirror for {type}.");
    }

    // A value the server leaves out falls back to the record's own parameter default (a button is enabled), else the type's.
    internal static string? Default(Type record, PropertyInfo property)
    {
        var parameter = record.GetConstructors().SelectMany(constructor => constructor.GetParameters())
            .FirstOrDefault(candidate => candidate.Name == property.Name && candidate.HasDefaultValue);
        return parameter?.DefaultValue switch
        {
            true => "true",
            double number when number != 0 => number.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture),
            int number when number != 0 => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            string text when text.Length > 0 => "'" + text.Replace("'", "\'", StringComparison.Ordinal) + "'",
            _ => null,
        };
    }

    // The constructor default of a wire member: its C# default or const client fallback, else what fromJson reads when it is absent.
    private string? ConstructorDefault(Type record, PropertyInfo property)
    {
        if (Fallbacks.TryGetValue((record, property.Name), out var fallback)) { return fallback.IsConst ? fallback.Dart : null; }
        if (Default(record, property) is { } value) { return value; }
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (ElementOf(type) is not null) { return "const []"; }
        if (type == typeof(bool)) { return "false"; }
        if (type == typeof(int) || type == typeof(long) || type == typeof(double) || type == typeof(decimal)) { return "0"; }
        return null;
    }

    private string Parameter(Type record, PropertyInfo property)
    {
        var field = FieldName(property);
        if (!Wire) { return $"required this.{field}"; }
        if (IsNullable(property)) { return $"this.{field}"; }
        return ConstructorDefault(record, property) is { } value ? $"this.{field} = {value}" : $"required this.{field}";
    }

    // One final class per record: its members, a const constructor and fromJson (and toJson for the wire models). The node models
    // pass the sealed base, the kind and the kind getter.
    internal string Record(Type type, string? extends = null, string? kind = null)
    {
        var name = Name(type);
        var properties = Properties(type);
        var dart = new StringBuilder();
        dart.Append($"final class {name}{(extends is null ? "" : $" extends {extends}")} {{\n");
        dart.Append($"  const {name}({{{string.Join(", ", properties.Select(property => Parameter(type, property)))}}});\n\n");
        if (kind is not null) { dart.Append($"  @override\n  String get kind => '{kind}';\n\n"); }
        foreach (var property in properties) { dart.Append($"  final {DartType(property)} {FieldName(property)};\n"); }
        dart.Append($"\n  factory {name}.fromJson(Map<String, dynamic> json) => {name}(\n");
        foreach (var property in properties) { dart.Append($"    {FieldName(property)}: {Read(type, property)},\n"); }
        dart.Append("  );\n");
        if (Wire)
        {
            dart.Append("\n  Map<String, Object?> toJson() => {\n");
            foreach (var property in properties)
            {
                var entry = $"'{JsonName(property)}': {Write(property.PropertyType, IsNullable(property), FieldName(property))}";
                // A member the C# record marks JsonIgnore(WhenWritingDefault) is omitted at its default, so the mirror must omit it too.
                dart.Append(OmitsWhenDefault(property) is { } guard ? $"    if ({guard}) {entry},\n" : $"    {entry},\n");
            }
            dart.Append("  };\n");
        }
        dart.Append("}\n\n");
        return dart.ToString();
    }

    private string? OmitsWhenDefault(PropertyInfo property)
    {
        var ignored = property.GetCustomAttributesData().Any(data =>
            data.AttributeType.Name == "JsonIgnoreAttribute"
            && data.NamedArguments.Any(argument => argument.MemberName == "Condition" && IsWhenWritingDefault(argument.TypedValue)));
        if (!ignored) { return null; }
        var field = FieldName(property);
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (property.PropertyType != type || !property.PropertyType.IsValueType) { return $"{field} != null"; }
        if (type == typeof(bool)) { return field; }
        if (type == typeof(int) || type == typeof(long) || type == typeof(decimal) || type == typeof(double)) { return $"{field} != 0"; }
        return null;
    }

    private static bool IsWhenWritingDefault(CustomAttributeTypedArgument argument)
        => argument.Value is { } value
            && (argument.ArgumentType.IsEnum
                ? System.Enum.GetName(argument.ArgumentType, value) == "WhenWritingDefault"
                : value.ToString() == "WhenWritingDefault");

    private string Read(Type record, PropertyInfo property)
    {
        var value = $"json['{JsonName(property)}']";
        if (Fallbacks.TryGetValue((record, property.Name), out var fallback))
        { return $"{Read(property.PropertyType, true, value)} ?? {fallback.Dart}"; }
        return Read(property.PropertyType, IsNullable(property), value, Default(record, property));
    }

    internal string Read(Type type, bool nullable, string value, string? fallback = null, int depth = 0)
    {
        var or = fallback is null ? "" : ", " + fallback;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (ElementOf(type) is { } element)
        {
            var item = depth == 0 ? "item" : $"item{depth}";
            return $"{(nullable ? $"{value} == null ? null : " : "")}[for (final {item} in _list({value})) {Read(element, false, item, null, depth + 1)}]";
        }
        if (type == typeof(string)) { return nullable ? $"_stringOrNull({value})" : $"_string({value}{or})"; }
        if (type == typeof(double) || (Wire && type == typeof(decimal))) { return nullable ? $"_doubleOrNull({value})" : $"_double({value}{or})"; }
        if (type == typeof(int) || (Wire && type == typeof(long))) { return nullable ? $"_intOrNull({value})" : $"_int({value}{or})"; }
        if (type == typeof(bool)) { return nullable ? $"_boolOrNull({value})" : $"_bool({value}{or})"; }
        if (Wire && type == typeof(DateTimeOffset)) { return nullable ? $"_dateTimeOrNull({value})" : $"_dateTime({value})"; }
        if (type == typeof(JsonElement)) { return value; }
        if (type.IsEnum && Wire && IsWireNamed(type))
        { return nullable ? $"{value} is String ? {Name(type)}.fromWire({value} as String) : null" : $"{Name(type)}.fromWire(_string({value}))"; }
        if (type.IsEnum) { return nullable ? $"_enumOrNull({Name(type)}.values, {value})" : $"_enum({Name(type)}.values, {value})"; }
        var parse = type == typeof(Node) ? "Node.fromJson" : $"{Name(type)}.fromJson";
        return nullable ? $"{value} is Map ? {parse}(_map({value})) : null" : $"{parse}(_map({value}))";
    }

    private string Write(Type type, bool nullable, string value, int depth = 0)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var dot = nullable ? "?." : ".";
        if (ElementOf(type) is { } element)
        {
            var item = depth == 0 ? "item" : $"item{depth}";
            var list = $"[for (final {item} in {value}{(nullable ? "!" : "")}) {Write(element, false, item, depth + 1)}]";
            return nullable ? $"{value} == null ? null : {list}" : list;
        }
        if (type == typeof(string) || type == typeof(double) || type == typeof(int) || type == typeof(bool) || type == typeof(long)
            || type == typeof(decimal) || type == typeof(JsonElement)) { return value; }
        if (type == typeof(DateTimeOffset)) { return $"_dateTimeJson({value})"; }
        if (type.IsEnum) { return IsWireNamed(type) ? $"{value}{dot}wire" : $"{value}{dot}index"; }
        return $"{value}{dot}toJson()";
    }
}
