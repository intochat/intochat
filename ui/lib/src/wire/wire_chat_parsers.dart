import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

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

enum WireMessageStatus { sending, running, failed, interrupted, other }

enum WireActivityStatus { running, failed, done }

enum WireModelSection { local, cloud }

enum WireModelAbility { tools, vision, voice, reasoning }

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
