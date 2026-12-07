/// Shared camelCase / PascalCase JSON map readers and `{ "value": ... }`
/// value-object unwrappers for headless workspace clients (`chat`, `friends`, `files`).
Object? pickJson(Map<String, dynamic> map, String camel, [String? pascal]) {
  if (map.containsKey(camel)) return map[camel];
  final p =
      pascal ??
      (camel.isEmpty ? camel : camel[0].toUpperCase() + camel.substring(1));
  return map.containsKey(p) ? map[p] : null;
}

String? unwrapJsonString(Object? value, {bool trim = true}) {
  if (value == null) return null;
  if (value is String) return trim ? value.trim() : value;
  if (value is Map) {
    final map = Map<String, dynamic>.from(value);
    final inner =
        pickJson(map, 'value') ?? pickJson(map, 'id') ?? pickJson(map, 'code');
    if (inner != null) return unwrapJsonString(inner, trim: trim);
  }
  final s = '$value';
  return trim ? s.trim() : s;
}

String jsonStr(
  Map<String, dynamic> map,
  String camel, {
  String? pascal,
  bool trim = true,
}) => unwrapJsonString(pickJson(map, camel, pascal), trim: trim) ?? '';

String? jsonStrOrNull(
  Map<String, dynamic> map,
  String camel, {
  String? pascal,
  bool trim = true,
}) {
  final s = unwrapJsonString(pickJson(map, camel, pascal), trim: trim);
  return (s == null || s.isEmpty) ? null : s;
}

bool jsonBool(
  Map<String, dynamic> map,
  String camel, {
  String? pascal,
  bool fallback = false,
}) {
  final v = pickJson(map, camel, pascal);
  if (v is bool) return v;
  if (v is String) return v.toLowerCase() == 'true';
  return fallback;
}

int jsonInt(
  Map<String, dynamic> map,
  String camel, {
  String? pascal,
  int fallback = 0,
}) => jsonIntOrNull(map, camel, pascal) ?? fallback;

int? jsonIntOrNull(Map<String, dynamic> map, String camel, [String? pascal]) {
  final v = pickJson(map, camel, pascal);
  if (v is int) return v;
  if (v is num) return v.toInt();
  if (v is String) return int.tryParse(v);
  return null;
}

double jsonDouble(
  Map<String, dynamic> map,
  String camel, {
  String? pascal,
  double fallback = 0.0,
}) {
  final v = pickJson(map, camel, pascal);
  if (v is double) return v;
  if (v is num) return v.toDouble();
  if (v is String) return double.tryParse(v) ?? fallback;
  return fallback;
}

DateTime? jsonDateOrNull(
  Map<String, dynamic> map,
  String camel, [
  String? pascal,
]) {
  final v = pickJson(map, camel, pascal);
  if (v is DateTime) return v.toUtc();
  if (v is String && v.trim().isNotEmpty) {
    return DateTime.tryParse(v.trim())?.toUtc();
  }
  return null;
}

List<Map<String, dynamic>> jsonMapList(
  Map<String, dynamic> map,
  String camel, [
  String? pascal,
]) {
  final v = pickJson(map, camel, pascal);
  if (v is List) {
    return [
      for (final item in v)
        if (item is Map) Map<String, dynamic>.from(item),
    ];
  }
  return const [];
}

List<String> jsonStringList(
  Map<String, dynamic> map,
  String camel, [
  String? pascal,
]) {
  final v = pickJson(map, camel, pascal);
  if (v is List) {
    return [
      for (final item in v)
        if (unwrapJsonString(item) case final s? when s.isNotEmpty) s,
    ];
  }
  return const [];
}

Map<String, dynamic> unwrapJsonPayload(Map<String, dynamic>? raw) {
  if (raw == null) return const {};
  final inner = pickJson(raw, 'value') ?? pickJson(raw, 'result');
  return inner is Map ? Map<String, dynamic>.from(inner) : raw;
}

int unwrapJsonInt(Map<String, dynamic>? raw, {int fallback = 0}) {
  if (raw == null) return fallback;
  final inner =
      pickJson(raw, 'value') ??
      pickJson(raw, 'count') ??
      pickJson(raw, 'cleared');
  if (inner is int) return inner;
  if (inner is num) return inner.toInt();
  if (inner is String) return int.tryParse(inner) ?? fallback;
  return fallback;
}
