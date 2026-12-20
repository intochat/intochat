import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'wire_tones.dart' show UiDensity;

part 'wire_control_parsers_extra.dart';

enum DiffChangeVariant { added, deleted, renamed, modified }

enum WireViewTransition {
  none,
  fadeThrough,
  sharedAxisX,
  sharedAxisZ,
  cameraFlyTo,
  heroMorph,
}

enum SurfaceVariantKind {
  toolbar,
  breadcrumb,
  code,
  scroll,
  studioFrame,
  recessed,
  elevated,
  acrylic,
  generic,
}

final class ParsedSurfaceVariant {
  const ParsedSurfaceVariant(
    this.kind, {
    this.language = 'code',
    this.targetWidth,
  });

  final SurfaceVariantKind kind;
  final String language;
  final double? targetWidth;
}

final RegExp _hunkHeaderNumbers = RegExp(
  r'@@\s*-(\d+)(?:,\d+)?\s+\+(\d+)(?:,\d+)?\s*@@',
);

(int oldLine, int newLine) parseDiffHunkStart(String header) {
  final match = _hunkHeaderNumbers.firstMatch(header);
  if (match == null) return (1, 1);
  return (
    int.tryParse(match.group(1) ?? '') ?? 1,
    int.tryParse(match.group(2) ?? '') ?? 1,
  );
}

bool isEmbedNeuronRefKind(String refKind) =>
    switch (refKind.trim().toLowerCase()) {
      'view' || 'child' || 'app' || 'unit' || '' => true,
      _ => false,
    };

bool isAppNeuronRefKind(String refKind) =>
    refKind.trim().toLowerCase() == 'app';

bool isDigitalBrainSourceName(String name) => name.trim() == 'DigitalBrain';

ParsedSurfaceVariant parseSurfaceVariant(String surfaceKind) {
  final kind = surfaceKind.trim().toLowerCase();
  switch (kind) {
    case 'toolbar':
      return const ParsedSurfaceVariant(SurfaceVariantKind.toolbar);
    case 'breadcrumb':
      return const ParsedSurfaceVariant(SurfaceVariantKind.breadcrumb);
    case 'scroll':
      return const ParsedSurfaceVariant(SurfaceVariantKind.scroll);
    case 'recessed':
      return const ParsedSurfaceVariant(SurfaceVariantKind.recessed);
    case 'elevated':
      return const ParsedSurfaceVariant(SurfaceVariantKind.elevated);
    case 'acrylic':
      return const ParsedSurfaceVariant(SurfaceVariantKind.acrylic);
  }
  if (kind == 'code' || kind.startsWith('code:')) {
    final idx = kind.indexOf(':');
    final lang = idx >= 0 ? kind.substring(idx + 1).trim() : 'code';
    return ParsedSurfaceVariant(
      SurfaceVariantKind.code,
      language: lang.isEmpty ? 'code' : lang,
    );
  }
  if (kind == 'studio-frame' || kind.startsWith('studio-frame:')) {
    final idx = kind.indexOf(':');
    final widthSpec = idx >= 0 ? kind.substring(idx + 1).trim() : '';
    return ParsedSurfaceVariant(
      SurfaceVariantKind.studioFrame,
      targetWidth: double.tryParse(widthSpec),
    );
  }
  return const ParsedSurfaceVariant(SurfaceVariantKind.generic);
}

List<String> splitSourceLines(String source) =>
    source.replaceAll('\r\n', '\n').split('\n');

final RegExp _numericPattern = RegExp(
  r'^\s*[$€£¥+\-−]?\s*\d[\d,.\s]*[%KMBkmb]?\s*$',
);

bool isNumericTableColumn(List<List<String>> rows, int columnIndex) {
  var nonEmpty = 0;
  for (final row in rows) {
    if (columnIndex >= row.length) continue;
    final cell = row[columnIndex].trim();
    if (cell.isEmpty || cell == '—' || cell == '-') continue;
    nonEmpty++;
    if (!_numericPattern.hasMatch(cell)) return false;
  }
  return nonEmpty > 0;
}

String humanizeFieldLabel(String rawName) {
  final tail = rawName.contains('/')
      ? rawName.substring(rawName.lastIndexOf('/') + 1)
      : rawName;
  if (tail.isEmpty) return '';
  if (tail.contains(' ') ||
      (tail[0].toUpperCase() == tail[0] && tail[0].toLowerCase() != tail[0])) {
    return tail;
  }
  final spaced = tail
      .replaceAllMapped(RegExp(r'([a-z0-9])([A-Z])'), (m) => '${m[1]} ${m[2]}')
      .replaceAll(RegExp(r'[-_]+'), ' ')
      .trim();
  if (spaced.isEmpty) return tail;
  return '${spaced[0].toUpperCase()}${spaced.substring(1)}';
}

IntentKind? parseIntentKind(Object? value) {
  final name = '$value'.toLowerCase();
  for (final kind in IntentKind.values) {
    if (kind.name.toLowerCase() == name) return kind;
  }
  return null;
}

final RegExp _intentAppKeyPattern = RegExp(r'^[a-z][a-z0-9-]*$');

bool isAllowedOpenWindowUri(Uri? uri) =>
    uri != null &&
    uri.scheme == 'os' &&
    uri.host == 'window' &&
    uri.path == '/open' &&
    uri.userInfo.isEmpty &&
    !uri.hasPort &&
    !uri.hasFragment;

bool isWindowUri(Uri? uri, String path) =>
    uri != null &&
    uri.scheme == 'os' &&
    uri.host == 'window' &&
    uri.path == path &&
    uri.userInfo.isEmpty &&
    !uri.hasPort &&
    !uri.hasFragment;

final RegExp _secretNamePattern = RegExp(r'^[A-Za-z0-9._/-]{1,128}$');

bool isValidSecretName(String name) => _secretNamePattern.hasMatch(name);

bool isValidIntentAppKey(String key) => _intentAppKeyPattern.hasMatch(key);

bool isTapBrainInput(String kind) => kind == 'tap';
bool isWildcardEdgeOrigin(String fromId) => fromId == '*';
bool isDraftBrainNode(String kind) => kind == 'draft';

String stripSignalAliasHash(String? signalLabel) {
  final raw = signalLabel ?? '';
  final hash = raw.indexOf('#');
  return hash < 0 ? raw : raw.substring(0, hash);
}

({int index, int seq, String alias, String traceId})? parseBrainReplayLabel(
  String? label,
  String prefix,
) {
  if (label == null || !label.startsWith(prefix)) return null;
  final parts = label.split(':');
  if (parts.length < 5) return null;
  final index = int.tryParse(parts[1]);
  final seq = int.tryParse(parts[2]);
  if (index == null || seq == null) return null;
  return (
    index: index,
    seq: seq,
    alias: parts[3],
    traceId: parts.sublist(4).join(':'),
  );
}

WireViewTransition parseViewTransition(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'fade-through' || 'fadethrough' => WireViewTransition.fadeThrough,
      'shared-axis-x' || 'sharedaxisx' => WireViewTransition.sharedAxisX,
      'shared-axis-z' || 'sharedaxisz' => WireViewTransition.sharedAxisZ,
      'camera-fly-to' || 'cameraflyto' => WireViewTransition.cameraFlyTo,
      'hero-morph' || 'heromorph' => WireViewTransition.heroMorph,
      _ => WireViewTransition.none,
    };

bool isFillingNeuronRefKind(String refKind, {String? neuronType}) {
  final kind = refKind.trim().toLowerCase();
  if (kind == 'viewport' || kind == 'webbrowser') return true;
  if (kind == 'child') {
    final type = neuronType?.trim();
    if (type == null || type.isEmpty) return true;
    return switch (type) {
      'control.chatThread' ||
      'control.canvas' ||
      'control.queryTable' ||
      'control.kanban' ||
      'control.codeDiff' => true,
      _ => false,
    };
  }
  return false;
}

