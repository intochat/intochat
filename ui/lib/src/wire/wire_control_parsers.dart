import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'wire_tones.dart' show UiDensity;

enum DiffChangeVariant { added, deleted, renamed, modified }

/// Canonical view and shell transition modes emitted by `IntoChat.OS.UI.ViewTransition`.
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

/// `os://window/{path}` for the shell's own sheets: `/secure` (Secret Vault)
/// and `/save-brain` (Save My Brain).
bool isWindowUri(Uri? uri, String path) =>
    uri != null &&
    uri.scheme == 'os' &&
    uri.host == 'window' &&
    uri.path == path &&
    uri.userInfo.isEmpty &&
    !uri.hasPort &&
    !uri.hasFragment;

final RegExp _secretNamePattern = RegExp(r'^[A-Za-z0-9._/-]{1,128}$');

/// A vault secret name an `os://window/secure` intent may preset.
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

enum FastChildControlKind {
  button,
  checkBox,
  toggleSwitch,
  tabStrip,
  comboBox,
  listBox,
  searchBox,
  slider,
  form,
}

bool isChildNeuronRefKind(String refKind) =>
    refKind.trim().toLowerCase() == 'child';

FastChildControlKind? parseFastChildControlKind(
  String? neuronType,
  Map<String, dynamic> propsMap,
) {
  final t = neuronType?.trim() ?? '';
  if (t.isEmpty || propsMap.isEmpty) return null;
  return switch (t) {
    'control.button' => FastChildControlKind.button,
    'control.checkBox' when propsMap['isOn'] is bool =>
      FastChildControlKind.checkBox,
    'control.toggleSwitch' when propsMap['isOn'] is bool =>
      FastChildControlKind.toggleSwitch,
    'control.tabStrip' when propsMap['selectedId'] is String =>
      FastChildControlKind.tabStrip,
    'control.comboBox' when propsMap['selectedId'] is String =>
      FastChildControlKind.comboBox,
    'control.listBox'
        when propsMap['selectedId'] is String ||
            propsMap['selectionMode'] == 'None' ||
            propsMap['onSelect'] != null =>
      FastChildControlKind.listBox,
    'control.searchBox'
        when propsMap['value'] is String || propsMap['onSearch'] != null =>
      FastChildControlKind.searchBox,
    'control.slider' when propsMap['value'] is num =>
      FastChildControlKind.slider,
    'control.form'
        when propsMap['fields'] is List &&
            (propsMap['fields'] as List).isNotEmpty =>
      FastChildControlKind.form,
    _ => null,
  };
}

bool isContainerSurfaceFillable(String surfaceKind) =>
    switch (parseSurfaceVariant(surfaceKind).kind) {
      SurfaceVariantKind.recessed ||
      SurfaceVariantKind.elevated ||
      SurfaceVariantKind.acrylic ||
      SurfaceVariantKind.studioFrame ||
      SurfaceVariantKind.generic => true,
      _ => false,
    };

String shellBodyTransitionSignature(Node body, String transition) {
  String describe(Node n, int depth) {
    if (depth > 2) return n.kind;
    return switch (n) {
      BrainSceneNode(:final selectedId, :final zoomTargetId) =>
        'brain:${selectedId ?? ''}:${zoomTargetId ?? ''}',
      WebBrowserNode(:final key, :final url) => 'browser:$key:$url',
      NeuronRefNode(:final refKind, :final neuronUri) =>
        'ref:$refKind:$neuronUri',
      SplitPaneNode(:final leading, :final trailing) =>
        'split:${describe(leading, depth + 1)}|${describe(trailing, depth + 1)}',
      ColumnNode(:final children) =>
        'col:${children.length}:${children.isEmpty ? '' : describe(children.first, depth + 1)}:${children.length < 2 ? '' : describe(children.last, depth + 1)}',
      SurfaceNode(:final surfaceKind, :final title, :final children) =>
        'surf:$surfaceKind:${title ?? ''}:${children.isEmpty ? '' : describe(children.first, depth + 1)}',
      CardNode(:final title, :final children) =>
        'card:$title:${children.isEmpty ? '' : describe(children.first, depth + 1)}',
      _ => n.kind,
    };
  }

  return '${parseViewTransition(transition).name}:${describe(body, 0)}';
}

enum WireApprovalState { pending, approved, rejected, error }

WireApprovalState parseWireApprovalState(String status) =>
    switch (status.trim().toLowerCase()) {
      'approved' => WireApprovalState.approved,
      'rejected' || 'denied' => WireApprovalState.rejected,
      'error' => WireApprovalState.error,
      _ => WireApprovalState.pending,
    };

enum WireChartKind { columns, line, area, pie }

WireChartKind parseWireChartKind(String kind) =>
    switch (kind.trim().toLowerCase()) {
      'line' => WireChartKind.line,
      'area' => WireChartKind.area,
      'pie' => WireChartKind.pie,
      _ => WireChartKind.columns,
    };

DiffChangeVariant parseWireDiffChangeVariant(String changeKind) =>
    switch (changeKind.trim().toLowerCase()) {
      'added' || 'add' || 'a' || 'new' => DiffChangeVariant.added,
      'deleted' || 'delete' || 'removed' || 'd' => DiffChangeVariant.deleted,
      'renamed' || 'rename' || 'r' => DiffChangeVariant.renamed,
      _ => DiffChangeVariant.modified,
    };

enum WireDraftChannel { email, slack, sms }

WireDraftChannel parseWireDraftChannel(String channel) =>
    switch (channel.trim().toLowerCase()) {
      'slack' => WireDraftChannel.slack,
      'sms' => WireDraftChannel.sms,
      _ => WireDraftChannel.email,
    };

enum WireDraftState { pending, sending, sent, scheduled, discarded, error }

WireDraftState parseWireDraftState(String status) =>
    switch (status.trim().toLowerCase()) {
      'sending' => WireDraftState.sending,
      'sent' => WireDraftState.sent,
      'scheduled' => WireDraftState.scheduled,
      'discarded' => WireDraftState.discarded,
      'error' => WireDraftState.error,
      _ => WireDraftState.pending,
    };

enum WireJobStepStatus { waiting, running, done, failed }

WireJobStepStatus parseWireJobStepStatus(String status) =>
    switch (status.trim().toLowerCase()) {
      'running' => WireJobStepStatus.running,
      'done' => WireJobStepStatus.done,
      'failed' || 'error' => WireJobStepStatus.failed,
      _ => WireJobStepStatus.waiting,
    };

enum WireJobState { running, done, cancelled, error }

WireJobState parseWireJobState(String status) =>
    switch (status.trim().toLowerCase()) {
      'done' => WireJobState.done,
      'cancelled' => WireJobState.cancelled,
      'error' || 'failed' => WireJobState.error,
      _ => WireJobState.running,
    };

enum WireSecretState { pending, entering, saved, skipped }

WireSecretState parseWireSecretState(String status) =>
    switch (status.trim().toLowerCase()) {
      'entering' => WireSecretState.entering,
      'saved' => WireSecretState.saved,
      'skipped' => WireSecretState.skipped,
      _ => WireSecretState.pending,
    };

enum WireActionRowGap { xs, sm, md }

WireActionRowGap parseActionRowGap(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'xs' => WireActionRowGap.xs,
      'md' || 'lg' => WireActionRowGap.md,
      _ => WireActionRowGap.sm,
    };

enum WireActionRowAlignment { start, end, spaceBetween }

WireActionRowAlignment parseActionRowAlignment(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'end' => WireActionRowAlignment.end,
      'space-between' || 'spacebetween' => WireActionRowAlignment.spaceBetween,
      _ => WireActionRowAlignment.start,
    };

bool isDangerButtonWire(String tone, Object? style, ButtonVariant? variant) {
  if (variant == ButtonVariant.dangerPrimary ||
      variant == ButtonVariant.dangerSecondary) {
    return true;
  }
  final t = tone.trim().toLowerCase();
  if (t == 'error' || t == 'danger') return true;
  if (style is String) {
    final s = style.trim().toLowerCase();
    return s == 'danger' || s == 'dangerprimary';
  }
  if (style is Map) {
    final st = '${style['tone'] ?? ''}'.trim().toLowerCase();
    return st == 'error' || st == 'danger';
  }
  return false;
}

/// If [signal] switches OS density (`gallery.setDensity` or
/// `settings.set-appearance` with `key == "density"`), returns the resolved
/// [UiDensity]; otherwise returns `null`.
UiDensity? parseDensityChangeCommand(String signal, Object? args) {
  final normalizedSignal = signal.trim().toLowerCase();
  if (normalizedSignal == 'gallery.setdensity') {
    if (args is Map) {
      final raw = args['density'] ?? args['Density'];
      if (raw is String && raw.trim().isNotEmpty) {
        return UiDensity.fromId(raw);
      }
    }
    return null;
  }
  if (normalizedSignal == 'settings.set-appearance') {
    if (args is Map) {
      final key = '${args['key'] ?? args['Key'] ?? ''}'.trim().toLowerCase();
      final val = args['value'] ?? args['Value'];
      if (key == 'density' && val is String && val.trim().isNotEmpty) {
        return UiDensity.fromId(val);
      }
    }
  }
  return null;
}
