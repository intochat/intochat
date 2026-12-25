import 'dart:convert';

enum VibeA2UiComponentKind { metric, chart, action, list, table, text }

class VibeA2UiComponent {
  const VibeA2UiComponent({
    required this.id,
    required this.kind,
    required this.label,
    this.value = '',
    this.items = const [],
  });

  final String id;
  final VibeA2UiComponentKind kind;
  final String label;
  final String value;
  final List<String> items;
}

class VibeA2UiSpec {
  const VibeA2UiSpec({
    required this.id,
    required this.title,
    this.subtitle,
    required this.components,
    required this.rawJson,
  });

  final String id;
  final String title;
  final String? subtitle;
  final List<VibeA2UiComponent> components;
  final String rawJson;
}

final _a2uiBlockPattern = RegExp(
  r'<a2ui\b[^>]*>([\s\S]*?)</a2ui>',
  caseSensitive: false,
);

List<VibeA2UiSpec> extractVibeA2UiSpecs(String text) {
  if (text.isEmpty) return const [];
  final specs = <VibeA2UiSpec>[];
  var index = 0;
  for (final match in _a2uiBlockPattern.allMatches(text)) {
    final raw = (match.group(1) ?? '').trim();
    if (raw.isEmpty) continue;
    final parsed = _parseSpec(raw, index);
    if (parsed != null) {
      specs.add(parsed);
      index++;
    }
  }
  return specs;
}

String stripVibeA2UiBlocks(String text) {
  if (text.isEmpty) return text;
  return text.replaceAll(_a2uiBlockPattern, '').trim();
}

VibeA2UiSpec? _parseSpec(String raw, int index) {
  try {
    final decoded = jsonDecode(raw);
    if (decoded is! Map<String, dynamic>) return null;
    final id = _asString(decoded['id']) ?? 'vibe-app-$index';
    final title = _asString(decoded['title']) ?? 'VibeOS App';
    final subtitle = _asString(decoded['subtitle']);
    final rawComponents = decoded['components'];
    final components = <VibeA2UiComponent>[];
    if (rawComponents is List) {
      for (var i = 0; i < rawComponents.length; i++) {
        final item = rawComponents[i];
        if (item is Map<String, dynamic>) {
          components.add(_parseComponent(item, i));
        }
      }
    }
    return VibeA2UiSpec(
      id: id,
      title: title,
      subtitle: subtitle,
      components: components,
      rawJson: raw,
    );
  } catch (_) {
    return null;
  }
}

VibeA2UiComponent _parseComponent(Map<String, dynamic> map, int index) {
  final id = _asString(map['id']) ?? 'cmp-$index';
  final kind = _parseKind(_asString(map['kind']) ?? _asString(map['type']));
  final label = _asString(map['label']) ?? _asString(map['title']) ?? id;
  final value = _asString(map['value']) ?? _asString(map['text']) ?? '';
  final rawItems = map['items'];
  final items = <String>[];
  if (rawItems is List) {
    for (final entry in rawItems) {
      if (entry != null) {
        items.add(entry.toString());
      }
    }
  }
  return VibeA2UiComponent(
    id: id,
    kind: kind,
    label: label,
    value: value,
    items: items,
  );
}

VibeA2UiComponentKind _parseKind(String? raw) {
  switch (raw?.trim().toLowerCase()) {
    case 'metric':
    case 'kpi':
    case 'stat':
      return VibeA2UiComponentKind.metric;
    case 'chart':
    case 'sparkline':
    case 'graph':
      return VibeA2UiComponentKind.chart;
    case 'action':
    case 'button':
      return VibeA2UiComponentKind.action;
    case 'list':
      return VibeA2UiComponentKind.list;
    case 'table':
      return VibeA2UiComponentKind.table;
    default:
      return VibeA2UiComponentKind.text;
  }
}

String? _asString(Object? value) {
  if (value == null) return null;
  final text = value.toString().trim();
  return text.isEmpty ? null : text;
}
