part of 'chat_workspace_client.dart';

({String? defaultModelId, List<ModelChoice> models}) _parseModelCatalog(
  Map<String, dynamic> json,
) {
  final rawModels = pickJson(json, 'models');
  if (rawModels is Map) {
    final map = Map<String, dynamic>.from(rawModels);
    final defaultId =
        jsonStrOrNull(map, 'defaultModelId') ??
        jsonStrOrNull(map, 'defaultModel');
    final rawOptions = jsonMapList(map, 'options');
    final options = rawOptions.isNotEmpty
        ? rawOptions
        : jsonMapList(map, 'models');
    final parsed = List<ModelChoice>.unmodifiable([
      for (final m in options) _parseModelChoice(m),
    ]);
    var resolvedDefault = defaultId;
    if (resolvedDefault == null) {
      for (final raw in options) {
        if (jsonBool(raw, 'isDefault')) {
          resolvedDefault = jsonStrOrNull(raw, 'id');
          break;
        }
      }
    }
    return (defaultModelId: resolvedDefault, models: parsed);
  }
  if (rawModels is List) {
    final parsed = List<ModelChoice>.unmodifiable([
      for (final item in rawModels)
        if (item is Map) _parseModelChoice(Map<String, dynamic>.from(item)),
    ]);
    return (defaultModelId: null, models: parsed);
  }
  return (defaultModelId: null, models: const []);
}

ModelChoice _parseModelChoice(Map<String, dynamic> m) {
  final id = jsonStr(m, 'id');
  final label =
      jsonStrOrNull(m, 'displayName') ??
      jsonStrOrNull(m, 'label') ??
      jsonStrOrNull(m, 'name') ??
      id;
  final provider = jsonStrOrNull(m, 'provider');
  final rawIcon = jsonStrOrNull(m, 'icon');
  final icon =
      rawIcon ??
      (provider != null && provider.isNotEmpty
          ? 'provider:${provider.toLowerCase()}'
          : null);
  final available = pickJson(m, 'ready') != null
      ? jsonBool(m, 'ready', fallback: true)
      : jsonBool(m, 'available', fallback: true);
  final local = pickJson(m, 'isLocal') != null
      ? jsonBool(m, 'isLocal')
      : (pickJson(m, 'local') != null ? jsonBool(m, 'local') : null);
  final section =
      jsonStrOrNull(m, 'section') ?? (local == true ? 'local' : 'cloud');
  final note = jsonStrOrNull(m, 'note') ?? jsonStrOrNull(m, 'reason');

  List<Object?>? abilities;
  final rawAbilities = pickJson(m, 'abilities');
  if (rawAbilities is List) {
    abilities = rawAbilities;
  } else {
    final inferred = <String>[
      if (jsonBool(m, 'supportsTools')) 'tools',
      if (jsonBool(m, 'supportsVision')) 'vision',
      if (jsonBool(m, 'supportsVoice')) 'voice',
      if (jsonBool(m, 'supportsReasoning')) 'reasoning',
    ];
    if (inferred.isNotEmpty) abilities = inferred;
  }

  return ModelChoice.fromJson(<String, dynamic>{
    'id': id,
    'label': label,
    'available': available,
    'section': section,
    'provider': ?provider,
    'icon': ?icon,
    'note': ?note,
    'local': ?local,
    if (pickJson(m, 'installable') != null)
      'installable': jsonBool(m, 'installable'),
    if (pickJson(m, 'tooBig') != null) 'tooBig': jsonBool(m, 'tooBig'),
    if (pickJson(m, 'downloading') != null)
      'downloading': jsonBool(m, 'downloading'),
    if (pickJson(m, 'progress') case final num prog)
      'progress': prog.toDouble(),
    'abilities': ?abilities,
  });
}

enum ChatThreadKind {
  ino,
  dm,
  room;

  static ChatThreadKind parse(Object? raw) {
    if (raw is int) {
      return switch (raw) {
        1 => ChatThreadKind.dm,
        2 => ChatThreadKind.room,
        _ => ChatThreadKind.ino,
      };
    }
    return switch ('${raw ?? ''}'.trim().toLowerCase()) {
      'directperson' ||
      'dm' ||
      'direct' ||
      'friend' ||
      'human' => ChatThreadKind.dm,
      'sharedroom' || 'room' || 'group' => ChatThreadKind.room,
      _ => ChatThreadKind.ino,
    };
  }
}

enum ChatEntryKind {
  message,
  callSummary,
  system,
  tool,
  artifact;

  static ChatEntryKind parse(Object? raw) {
    if (raw is int) {
      return switch (raw) {
        1 => ChatEntryKind.callSummary,
        2 => ChatEntryKind.system,
        3 => ChatEntryKind.tool,
        4 => ChatEntryKind.artifact,
        _ => ChatEntryKind.message,
      };
    }
    return switch ('${raw ?? ''}'.trim().toLowerCase().replaceAll('-', '_')) {
      'call_summary' || 'callsummary' || 'call' => ChatEntryKind.callSummary,
      'system' || 'notice' => ChatEntryKind.system,
      'tool' => ChatEntryKind.tool,
      'artifact' => ChatEntryKind.artifact,
      _ => ChatEntryKind.message,
    };
  }
}

enum ChatRunStatus {
  idle,
  running,
  streaming,
  failed;

  static ChatRunStatus parse(Object? raw) {
    if (raw is int) {
      return switch (raw) {
        1 => ChatRunStatus.running,
        2 => ChatRunStatus.streaming,
        3 => ChatRunStatus.failed,
        _ => ChatRunStatus.idle,
      };
    }
    return switch ('${raw ?? ''}'.trim().toLowerCase()) {
      'running' || 'thinking' || 'working' => ChatRunStatus.running,
      'streaming' => ChatRunStatus.streaming,
      'failed' || 'error' => ChatRunStatus.failed,
      _ => ChatRunStatus.idle,
    };
  }

  bool get isBusy =>
      this == ChatRunStatus.running || this == ChatRunStatus.streaming;
}
