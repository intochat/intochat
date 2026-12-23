import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/actions/button.dart';
import '../../primitives/primitives.dart' show IcInlineSaveState, TagTone;
import '../../theme/tokens/ui_tones.dart';
import '../cards/approval_card.dart';
import '../cards/chart/chart_card.dart';

export '../../theme/tokens/ui_tones.dart';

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

enum WireActionRowGap { xs, sm, md }

enum WireActionRowAlignment { start, end, spaceBetween }

ApprovalState parseApprovalState(String status) =>
    switch (status.trim().toLowerCase()) {
      'approved' => ApprovalState.approved,
      'rejected' || 'denied' => ApprovalState.rejected,
      'error' => ApprovalState.error,
      _ => ApprovalState.pending,
    };

UiMixButtonStyle parseButtonVariant(ButtonVariant variant) => switch (variant) {
  ButtonVariant.primary => UiMixButtonStyle.primary,
  ButtonVariant.secondary => UiMixButtonStyle.secondary,
  ButtonVariant.soft => UiMixButtonStyle.soft,
  ButtonVariant.ghost => UiMixButtonStyle.ghost,
  ButtonVariant.dangerPrimary => UiMixButtonStyle.dangerPrimary,
  ButtonVariant.dangerSecondary => UiMixButtonStyle.danger,
  ButtonVariant.link => UiMixButtonStyle.link,
};

IcControlSize mapControlSize(ControlSize size) => switch (size) {
  ControlSize.sm => IcControlSize.sm,
  ControlSize.md => IcControlSize.md,
  ControlSize.lg => IcControlSize.lg,
};

IcInlineSaveState parseInlineSaveState(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'dirty' => IcInlineSaveState.dirty,
      'saving' => IcInlineSaveState.saving,
      'saved' => IcInlineSaveState.saved,
      'invalid' || 'error' => IcInlineSaveState.invalid,
      _ => IcInlineSaveState.idle,
    };

UiMixButtonStyle parseButtonStyle(String style, String tone) =>
    switch (style.trim().toLowerCase()) {
      'primary' => UiMixButtonStyle.primary,
      'soft' => UiMixButtonStyle.soft,
      'ghost' => UiMixButtonStyle.ghost,
      'danger' || 'dangersecondary' || 'danger-secondary' =>
        UiMixButtonStyle.danger,
      'dangerprimary' || 'danger-primary' => UiMixButtonStyle.dangerPrimary,
      'link' => UiMixButtonStyle.link,
      _ when parseUiNodeTone(tone) == UiNodeTone.accent =>
        UiMixButtonStyle.primary,
      _ => UiMixButtonStyle.secondary,
    };

IcControlSize? parseControlSize(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'sm' || 'small' || 'compact' => IcControlSize.sm,
      'md' || 'medium' || 'default' => IcControlSize.md,
      'lg' || 'large' => IcControlSize.lg,
      _ => null,
    };

ChartKind parseChartKind(String kind) => switch (kind.trim().toLowerCase()) {
  'line' => ChartKind.line,
  'area' => ChartKind.area,
  'pie' => ChartKind.pie,
  _ => ChartKind.columns,
};

(String, TagTone) parseDiffChangeBadge(String changeKind) =>
    switch (changeKind.trim().toLowerCase()) {
      'added' || 'add' || 'a' || 'new' => ('A', TagTone.done),
      'deleted' || 'delete' || 'removed' || 'd' => ('D', TagTone.error),
      'renamed' || 'rename' || 'r' => ('R', TagTone.accent),
      _ => ('M', TagTone.working),
    };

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

bool isChildNeuronRefKind(String refKind) =>
    refKind.trim().toLowerCase() == 'child';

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

bool isContainerSurfaceFillable(String surfaceKind) =>
    switch (parseSurfaceVariant(surfaceKind).kind) {
      SurfaceVariantKind.recessed ||
      SurfaceVariantKind.elevated ||
      SurfaceVariantKind.acrylic ||
      SurfaceVariantKind.studioFrame ||
      SurfaceVariantKind.generic => true,
      _ => false,
    };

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
final RegExp _secretNamePattern = RegExp(r'^[A-Za-z0-9._/-]{1,128}$');

bool isAllowedOpenWindowUri(Uri? uri) => isWindowUri(uri, '/open');

bool isWindowUri(Uri? uri, String path) =>
    uri != null &&
    uri.scheme == 'os' &&
    uri.host == 'window' &&
    uri.path == path &&
    uri.userInfo.isEmpty &&
    !uri.hasPort &&
    !uri.hasFragment;

bool isValidSecretName(String name) => _secretNamePattern.hasMatch(name);
bool isValidIntentAppKey(String key) => _intentAppKeyPattern.hasMatch(key);

String inferAppIdFromViewPath(String view) {
  final trimmed = view.trim().toLowerCase();
  final appsIdx = trimmed.indexOf('/apps/');
  final String? rest = appsIdx >= 0
      ? trimmed.substring(appsIdx + 6)
      : trimmed.startsWith('apps/')
      ? trimmed.substring(5)
      : null;
  if (rest != null) {
    final slash = rest.indexOf('/');
    final seg = (slash >= 0 ? rest.substring(0, slash) : rest).trim();
    if (seg.isNotEmpty) return seg;
  }
  return 'ino';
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

WireActionRowGap parseActionRowGap(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'xs' => WireActionRowGap.xs,
      'md' || 'lg' => WireActionRowGap.md,
      _ => WireActionRowGap.sm,
    };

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

UiDensity? parseDensityChangeCommand(String signal, Object? args) {
  final normalizedSignal = signal.trim().toLowerCase();
  if (normalizedSignal == 'gallery.setdensity' && args is Map) {
    final raw = args['density'] ?? args['Density'];
    if (raw is String && raw.trim().isNotEmpty) return UiDensity.fromId(raw);
    return null;
  }
  if (normalizedSignal == 'settings.set-appearance' && args is Map) {
    final key = '${args['key'] ?? args['Key'] ?? ''}'.trim().toLowerCase();
    final val = args['value'] ?? args['Value'];
    if (key == 'density' && val is String && val.trim().isNotEmpty) {
      return UiDensity.fromId(val);
    }
  }
  return null;
}
