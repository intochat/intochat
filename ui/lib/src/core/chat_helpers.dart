import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:mime/mime.dart';

enum WireMessageRole { user, assistant, other }

enum WireAvatarKind { agent, person, room, squad }

enum WireMessageStatus { sending, running, failed, interrupted, other }

enum WireActivityStatus { running, failed, done }

enum WireModelSection { local, cloud }

enum WireModelAbility { tools, vision, voice, reasoning }

enum WireAttachmentKind { image, file, voiceNote }

WireMessageRole parseMessageRole(String role) =>
    switch (role.trim().toLowerCase()) {
      'user' => WireMessageRole.user,
      'assistant' => WireMessageRole.assistant,
      _ => WireMessageRole.other,
    };

WireAvatarKind parseAvatarKind(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'person' => WireAvatarKind.person,
      'room' => WireAvatarKind.room,
      'squad' => WireAvatarKind.squad,
      _ => WireAvatarKind.agent,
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
    section.trim().toLowerCase() == 'local'
    ? WireModelSection.local
    : WireModelSection.cloud;

WireModelAbility? parseModelAbility(String ability) =>
    WireModelAbility.values.asNameMap()[ability.trim().toLowerCase()];

WireAttachmentKind parseAttachmentKind(String? raw) =>
    switch (raw?.trim().toLowerCase()) {
      'voice-note' => WireAttachmentKind.voiceNote,
      'image' => WireAttachmentKind.image,
      _ => WireAttachmentKind.file,
    };

String mediaTypeForFileName(String name) =>
    lookupMimeType(name) ?? 'application/octet-stream';

String audioExtensionForMime(String mimeType) {
  final ext = extensionFromMime(mimeType.split(';').first.trim().toLowerCase());
  return ext == null ? '.wav' : '.$ext';
}

String? displayModelName(String? label) {
  final name = label?.trim();
  if (name == null || name.isEmpty) return null;
  return switch (name.toLowerCase()) {
    'default' || 'host' || 'host/default' => null,
    _ => name,
  };
}

bool isOnlinePresence(String? raw) => raw?.trim().toLowerCase() == 'online';
bool isInstallableModelNote(String? note) =>
    note != null && note.trimLeft().startsWith('Install');
bool isApiKeyModelNote(String? note) =>
    note != null &&
    (note.toLowerCase().contains('api key') ||
        note.toLowerCase().contains('add a key'));
bool isAutoModelId(String modelId) => modelId.toLowerCase() == 'auto';
bool isAutoOrSparkModelId(String? modelId) =>
    modelId == 'auto' || modelId == 'intochat/spark-free';
bool isRegenerateRetryKey(String key) => key.startsWith('regenerate:');
bool isNoneRoute(String route) => route == 'none';
String normalizeMessageRoleKey(String role) => role.trim().toLowerCase();

bool isCloudSparkModelChoice(ModelChoice choice) {
  final id = choice.id.toLowerCase();
  final label = choice.label.toLowerCase();
  return id == 'auto' ||
      id.contains('spark') ||
      id.startsWith('intochat/') ||
      label.contains('free spark') ||
      label.contains('intochat cloud');
}

String? findFreeSparkModelId(List<ModelChoice>? models) {
  if (models == null) return null;
  for (final choice in models) {
    if (choice.id.toLowerCase().contains('spark') ||
        choice.label.toLowerCase().contains('free spark')) {
      return choice.id;
    }
  }
  return null;
}

String? resolveKeyedProviderId(ModelChoice choice) {
  final raw = (choice.icon ?? '').trim().toLowerCase();
  final stripped = raw.startsWith('provider:')
      ? raw.substring('provider:'.length)
      : raw;
  return switch (stripped) {
    'openai' => 'openai',
    'anthropic' => 'anthropic',
    'google' || 'gemini' => 'google',
    'openrouter' => 'openrouter',
    'xai' || 'grok' => 'xai',
    'azurefoundry' || 'azure-foundry' => 'azure-foundry',
    _ => _inferProviderFromModelId(choice.id.toLowerCase()),
  };
}

String? _inferProviderFromModelId(String id) {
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

final RegExp _stallTimeoutPattern = RegExp(
  r'timed?\s*out|timeout|took too long|stalled|stall\b|response did not arrive on time|deadline exceeded',
  caseSensitive: false,
);
final RegExp _whitespacePattern = RegExp(r'\s+');
final RegExp _turnKeyPattern = RegExp(
  r'^(?:turn|voice|transcript|said)[:/_-]([A-Za-z0-9_-]+)',
  caseSensitive: false,
);
final RegExp _toolWordSeparator = RegExp(r'[_-]+');

bool isStallOrTimeoutMessage(String combined) =>
    _stallTimeoutPattern.hasMatch(combined);

String normalizeTranscriptText(String text) =>
    text.trim().toLowerCase().replaceAll(_whitespacePattern, ' ');

String? extractTranscriptTurnKey(String id) {
  final trimmed = id.trim();
  if (trimmed.isEmpty) return null;
  return _turnKeyPattern.firstMatch(trimmed)?.group(1)?.toLowerCase();
}

bool matchesSlashQuery(String rawText, String command, String description) {
  final q = rawText.substring(1).trim().toLowerCase();
  if (q.isEmpty) return true;
  return command.toLowerCase().contains(q) ||
      description.toLowerCase().contains(q);
}

const _knownToolLabels = <String, (String, String)>{
  'tools_search': ('Searching tools…', 'Searched tools'),
  'tool_search': ('Searching tools…', 'Searched tools'),
  'screen_compose': ('Composing screen…', 'Composed screen'),
  'compose_screen': ('Composing screen…', 'Composed screen'),
  'web_search': ('Searching the web…', 'Searched the web'),
  'search_web': ('Searching the web…', 'Searched the web'),
  'memory_search': ('Searching memory…', 'Searched memory'),
  'file_read': ('Reading file…', 'Read file'),
  'file_write': ('Writing file…', 'Wrote file'),
  'shell_exec': ('Running command…', 'Ran command'),
  'list_records': ('Listing records…', 'Listed records'),
};

String formatWireActivityLabel(String rawTitle, {required bool running}) {
  final trimmed = rawTitle.trim();
  if (trimmed.isEmpty) return running ? 'Working…' : 'Completed step';
  if (trimmed.contains(' ') && !trimmed.contains('_')) {
    return running && !trimmed.endsWith('…') && !trimmed.endsWith('...')
        ? '$trimmed…'
        : trimmed;
  }
  final norm = trimmed.toLowerCase();
  final tail = norm.contains('.') ? norm.split('.').last : norm;
  final known = _knownToolLabels[norm] ?? _knownToolLabels[tail];
  if (known != null) return running ? known.$1 : known.$2;
  final words = tail.split(_toolWordSeparator).where((w) => w.isNotEmpty);
  if (words.isEmpty) return trimmed;
  final first = words.first;
  final verb = running
      ? (first.endsWith('ing')
            ? _cap(first)
            : first.endsWith('e') && !first.endsWith('ee') && first.length > 2
            ? '${_cap(first.substring(0, first.length - 1))}ing'
            : '${_cap(first)}ing')
      : _cap(first);
  final rest = words.skip(1).join(' ');
  final phrase = rest.isEmpty ? verb : '$verb $rest';
  return running ? '$phrase…' : phrase;
}

String _cap(String w) =>
    w.isEmpty ? w : '${w[0].toUpperCase()}${w.substring(1)}';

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

WireTextDelta? parseTextDelta(Map<String, dynamic> payload) {
  final rawEntry = payload['entry'];
  final entry = rawEntry is String
      ? rawEntry.trim()
      : rawEntry is Map && rawEntry['value'] is String
      ? (rawEntry['value'] as String).trim()
      : null;
  final delta = payload['delta'];
  final rawAt = payload['at'];
  if (entry == null || entry.isEmpty || delta is! String || rawAt is! num) {
    return null;
  }
  final at = rawAt.toInt();
  return at < 0 ? null : WireTextDelta(entry: entry, delta: delta, at: at);
}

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
  if (!_deviceModelNamePattern.hasMatch(device) || modelId.trim().isEmpty) {
    return null;
  }
  return ParsedDeviceModelId(device, modelId);
}
