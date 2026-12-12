import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import 'app_tile.dart';
import 'ui_tokens.dart' show UiDensity;

/// Semantic node tone resolved across `Badge`, `TagPill`, `Text`, and `InfoBar`.
enum UiNodeTone { neutral, accent, done, working, error }

/// Resolves all C# semantic tone strings (`accent`, `ok`, `info`, `warn`, `needs-you`, `idle`, etc.).
UiNodeTone nodeToneOf(String tone) => parseUiNodeTone(tone);

enum WireMessageRole { user, assistant, other }

/// The model's name as a person reads it under a reply; null for an internal id
/// such as the host's `default`, which says nothing to a person.
String? displayModelName(String? label) {
  final name = label?.trim();
  if (name == null || name.isEmpty) return null;
  return switch (name.toLowerCase()) {
    'default' || 'host' || 'host/default' => null,
    _ => name,
  };
}

/// How a thread header draws its avatar (`ChatThreadProps.AvatarKind`).
enum WireAvatarKind { agent, person, room, squad }

WireAvatarKind parseAvatarKind(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'person' => WireAvatarKind.person,
      'room' => WireAvatarKind.room,
      'squad' => WireAvatarKind.squad,
      _ => WireAvatarKind.agent,
    };

/// Whether a thread header's presence line (`ChatThreadProps.Presence`) says
/// the other side is there now.
bool isOnlinePresence(String? raw) => raw?.trim().toLowerCase() == 'online';

/// The media type a picked file is uploaded as, from its extension.
String mediaTypeForFileName(String name) {
  final dot = name.lastIndexOf('.');
  final ext = dot < 0 ? '' : name.substring(dot + 1).toLowerCase();
  return switch (ext) {
    'png' => 'image/png',
    'jpg' || 'jpeg' => 'image/jpeg',
    'gif' => 'image/gif',
    'webp' => 'image/webp',
    'pdf' => 'application/pdf',
    'md' || 'markdown' || 'mdx' => 'text/markdown',
    'csv' || 'tsv' => 'text/csv',
    'json' || 'jsonl' || 'arb' => 'application/json',
    'yaml' || 'yml' => 'application/x-yaml',
    'txt' ||
    'log' ||
    'cs' ||
    'dart' ||
    'ts' ||
    'tsx' ||
    'py' ||
    'rb' ||
    'go' ||
    'rs' ||
    'java' ||
    'kt' ||
    'swift' ||
    'c' ||
    'h' ||
    'cpp' ||
    'hpp' ||
    'sql' ||
    'toml' ||
    'ini' ||
    'cfg' ||
    'env' ||
    'feature' ||
    'proto' => 'text/plain',
    'wav' => 'audio/wav',
    'mp3' => 'audio/mpeg',
    'ogg' || 'oga' || 'opus' => 'audio/ogg',
    'm4a' || 'mp4' => 'audio/mp4',
    'webm' => 'audio/webm',
    'sqlite' || 'sqlite3' || 'db' => 'application/vnd.sqlite3',
    _ => 'application/octet-stream',
  };
}

enum WireAttachmentKind { image, file, voiceNote }

WireAttachmentKind parseAttachmentKind(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'voice-note' => WireAttachmentKind.voiceNote,
      'image' => WireAttachmentKind.image,
      _ => WireAttachmentKind.file,
    };

String audioExtensionForMime(String mimeType) {
  final normalized = mimeType.split(';').first.trim().toLowerCase();
  return switch (normalized) {
    'audio/webm' => '.webm',
    'audio/ogg' || 'audio/opus' => '.ogg',
    'audio/mp4' || 'audio/x-m4a' => '.m4a',
    'audio/mpeg' || 'audio/mp3' => '.mp3',
    _ => '.wav',
  };
}

enum WireMessageStatus { sending, running, failed, interrupted, other }

enum WireActivityStatus { running, failed, done }

enum WireModelSection { local, cloud }

enum WireModelAbility { tools, vision, voice, reasoning }

enum TextToneVariant { muted, strong, semantic }

enum DiffChangeVariant { added, deleted, renamed, modified }

/// Canonical view and shell transition modes emitted by `IntoChat.OS.UI.ViewTransition`.
enum WireViewTransition {
  none,
  fadeThrough,
  sharedAxisX,
  sharedAxisZ,
  cameraFlyTo,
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

UiNodeTone parseUiNodeTone(String tone) => switch (tone.trim().toLowerCase()) {
  'accent' ||
  'primary' ||
  'info' ||
  'needs-you' ||
  'needs_you' ||
  'needsyou' => UiNodeTone.accent,
  'done' ||
  'ok' ||
  'success' ||
  'positive' ||
  'connected' ||
  'saved' => UiNodeTone.done,
  'working' ||
  'warn' ||
  'warning' ||
  'pending' ||
  'running' ||
  'syncing' ||
  'saving' => UiNodeTone.working,
  'error' ||
  'danger' ||
  'critical' ||
  'failed' ||
  'destructive' => UiNodeTone.error,
  _ => UiNodeTone.neutral,
};

(TextToneVariant, UiNodeTone) parseTextTone(String raw) {
  final lower = raw.trim().toLowerCase();
  return switch (lower) {
    'muted' ||
    'subtle' ||
    'ghost' => (TextToneVariant.muted, UiNodeTone.neutral),
    'strong' => (TextToneVariant.strong, UiNodeTone.neutral),
    _ => (TextToneVariant.semantic, parseUiNodeTone(lower)),
  };
}

WireMessageRole parseMessageRole(String role) =>
    switch (role.trim().toLowerCase()) {
      'user' => WireMessageRole.user,
      'assistant' => WireMessageRole.assistant,
      _ => WireMessageRole.other,
    };

WireMessageStatus parseMessageStatus(String status) =>
    switch (status.trim().toLowerCase()) {
      'sending' => WireMessageStatus.sending,
      'running' => WireMessageStatus.running,
      'failed' => WireMessageStatus.failed,
      'interrupted' => WireMessageStatus.interrupted,
      _ => WireMessageStatus.other,
    };

WireActivityStatus parseActivityStatus(String status) =>
    switch (status.trim().toLowerCase()) {
      'running' || 'working' => WireActivityStatus.running,
      'failed' || 'error' => WireActivityStatus.failed,
      _ => WireActivityStatus.done,
    };

WireModelSection parseModelSection(String section) =>
    switch (section.trim().toLowerCase()) {
      'local' => WireModelSection.local,
      _ => WireModelSection.cloud,
    };

WireModelAbility? parseModelAbility(String ability) =>
    switch (ability.trim().toLowerCase()) {
      'tools' => WireModelAbility.tools,
      'vision' => WireModelAbility.vision,
      'voice' => WireModelAbility.voice,
      'reasoning' => WireModelAbility.reasoning,
      _ => null,
    };

bool isInstallableModelNote(String? note) =>
    note != null && note.trimLeft().startsWith('Install');

/// Maps a model card's provider name or icon key (`OpenAI`, `provider:anthropic`,
/// `claude-sonnet-4-6`, etc.) to the canonical keyed provider ID accepted by
/// `PUT /brains/{brainId}/entries/provider:{id}` and `IModelCatalog.SaveProviderCredential`.
String? resolveKeyedProviderId(ModelChoice choice) {
  final raw = (choice.icon ?? '').trim().toLowerCase();
  final stripped = raw.startsWith('provider:')
      ? raw.substring('provider:'.length)
      : raw;
  switch (stripped) {
    case 'openai':
      return 'openai';
    case 'anthropic':
      return 'anthropic';
    case 'google' || 'gemini':
      return 'google';
    case 'openrouter':
      return 'openrouter';
    case 'xai' || 'grok':
      return 'xai';
    case 'azurefoundry' || 'azure-foundry':
      return 'azure-foundry';
  }
  final id = choice.id.toLowerCase();
  if (id.contains('/')) return 'openrouter';
  if (id.startsWith('claude')) return 'anthropic';
  if (id.startsWith('gemini')) return 'google';
  if (id.startsWith('grok')) return 'xai';
  if (id.startsWith('gpt-') ||
      id.startsWith('o1') ||
      id.startsWith('o3') ||
      id.startsWith('o4')) {
    return 'openai';
  }
  return null;
}

bool isApiKeyModelNote(String? note) {
  if (note == null) return false;
  final lower = note.toLowerCase();
  return lower.contains('api key') || lower.contains('add a key');
}

bool isRegenerateRetryKey(String key) => key.startsWith('regenerate:');

final class WireTextDelta {
  const WireTextDelta({
    required this.entry,
    required this.delta,
    required this.at,
  });

  final String entry;
  final String delta;
  final int at;
}

/// Parses an ephemeral `TextDelta` payload (`{id, entry, delta, at}`),
/// accepting `entry` as either a plain string (`EntryIdJsonConverter`) or
/// an object (`{value: ...}`).
WireTextDelta? parseTextDelta(Map<String, dynamic> payload) {
  final rawEntry = payload['entry'];
  final String? entry;
  if (rawEntry is String) {
    entry = rawEntry.trim();
  } else if (rawEntry is Map) {
    final value = rawEntry['value'];
    entry = value is String ? value.trim() : null;
  } else {
    entry = null;
  }
  final delta = payload['delta'];
  final rawAt = payload['at'];
  if (entry == null || entry.isEmpty || delta is! String || rawAt is! num) {
    return null;
  }
  final at = rawAt.toInt();
  if (at < 0) return null;
  return WireTextDelta(entry: entry, delta: delta, at: at);
}

/// Extracts `active.reply` from an `IConversation.Read` response when
/// `active.runId` matches [entry] (`"{runId}/reply"` or `runId`).
String? parseActiveConversationReply(Map<String, dynamic>? view, String entry) {
  if (view == null) return null;
  final active = view['active'] ?? view['Active'];
  if (active is! Map) return null;
  final runId = active['runId'] ?? active['RunId'];
  final reply = active['reply'] ?? active['Reply'];
  if (runId is String &&
      reply is String &&
      (entry == '$runId/reply' || entry == runId)) {
    return reply;
  }
  return null;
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
    if (seg.isNotEmpty) {
      final norm = IcAppIcon.normalizeAppId(seg);
      if (IcAppIcon.isKnownAppId(norm)) return norm;
    }
  }
  return 'ino';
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

/// Parsed components of a `device:{name}/{modelId}` wire model identifier,
/// or `null` when [raw] is not a valid device model id.
final class ParsedDeviceModelId {
  const ParsedDeviceModelId(this.device, this.modelId);

  final String device;
  final String modelId;
}

final RegExp _deviceModelNamePattern = RegExp(r'^[A-Za-z0-9._-]{1,64}$');

ParsedDeviceModelId? parseDeviceModelId(String raw) {
  if (!raw.startsWith('device:')) return null;
  final rest = raw.substring('device:'.length);
  final slash = rest.indexOf('/');
  if (slash < 1 || slash > 64 || slash >= rest.length - 1) return null;
  final device = rest.substring(0, slash);
  final modelId = rest.substring(slash + 1);
  if (!_deviceModelNamePattern.hasMatch(device)) return null;
  if (modelId.trim().isEmpty) return null;
  return ParsedDeviceModelId(device, modelId);
}

// --- Pure wire string-to-enum parsers (keeps lib/src/nodes/ free of string literals per House Rule #21) ---

enum WireApprovalState { pending, approved, rejected, error }

WireApprovalState parseWireApprovalState(String status) =>
    switch (status.trim().toLowerCase()) {
      'approved' => WireApprovalState.approved,
      'rejected' || 'denied' => WireApprovalState.rejected,
      'error' => WireApprovalState.error,
      _ => WireApprovalState.pending,
    };

enum WireInlineSaveState { idle, dirty, saving, saved, invalid }

WireInlineSaveState parseWireInlineSaveState(String raw) =>
    switch (raw.trim().toLowerCase()) {
      'dirty' => WireInlineSaveState.dirty,
      'saving' => WireInlineSaveState.saving,
      'saved' => WireInlineSaveState.saved,
      'invalid' || 'error' => WireInlineSaveState.invalid,
      _ => WireInlineSaveState.idle,
    };

enum WireButtonStyleKind {
  primary,
  secondary,
  soft,
  ghost,
  danger,
  dangerPrimary,
  link,
}

WireButtonStyleKind parseWireButtonStyleKind(String style, String tone) =>
    switch (style.trim().toLowerCase()) {
      'primary' => WireButtonStyleKind.primary,
      'soft' => WireButtonStyleKind.soft,
      'ghost' => WireButtonStyleKind.ghost,
      'danger' || 'dangersecondary' || 'danger-secondary' =>
        WireButtonStyleKind.danger,
      'dangerprimary' || 'danger-primary' => WireButtonStyleKind.dangerPrimary,
      'link' => WireButtonStyleKind.link,
      _ when parseUiNodeTone(tone) == UiNodeTone.accent =>
        WireButtonStyleKind.primary,
      _ => WireButtonStyleKind.secondary,
    };

enum WireControlSizeKind { sm, md, lg }

WireControlSizeKind? parseWireControlSizeKind(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'sm' || 'small' || 'compact' => WireControlSizeKind.sm,
      'md' || 'medium' || 'default' => WireControlSizeKind.md,
      'lg' || 'large' => WireControlSizeKind.lg,
      _ => null,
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

