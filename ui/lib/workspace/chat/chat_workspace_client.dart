import 'dart:async';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../src/composition/brain_session_controller.dart';

Object? _pick(Map<String, dynamic> map, String camel, [String? pascal]) {
  if (map.containsKey(camel)) return map[camel];
  final p =
      pascal ??
      (camel.isEmpty ? camel : camel[0].toUpperCase() + camel.substring(1));
  if (map.containsKey(p)) return map[p];
  return null;
}

String? _unwrapString(Object? value) {
  if (value == null) return null;
  if (value is String) return value.trim();
  if (value is Map) {
    final map = Map<String, dynamic>.from(value);
    final inner = _pick(map, 'value') ?? _pick(map, 'id');
    if (inner != null) return _unwrapString(inner);
  }
  return '$value'.trim();
}

String _str(Map<String, dynamic> map, String camel, [String? pascal]) =>
    _unwrapString(_pick(map, camel, pascal)) ?? '';

String? _strOrNull(Map<String, dynamic> map, String camel, [String? pascal]) {
  final s = _unwrapString(_pick(map, camel, pascal));
  return (s == null || s.isEmpty) ? null : s;
}

bool _bool(
  Map<String, dynamic> map,
  String camel, {
  String? pascal,
  bool fallback = false,
}) {
  final v = _pick(map, camel, pascal);
  if (v is bool) return v;
  if (v is String) return v.toLowerCase() == 'true';
  return fallback;
}

int _int(
  Map<String, dynamic> map,
  String camel, {
  String? pascal,
  int fallback = 0,
}) {
  final v = _pick(map, camel, pascal);
  if (v is int) return v;
  if (v is num) return v.toInt();
  if (v is String) return int.tryParse(v) ?? fallback;
  return fallback;
}

DateTime? _dateOrNull(
  Map<String, dynamic> map,
  String camel, [
  String? pascal,
]) {
  final v = _pick(map, camel, pascal);
  if (v is DateTime) return v.toUtc();
  if (v is String && v.trim().isNotEmpty) {
    return DateTime.tryParse(v.trim())?.toUtc();
  }
  return null;
}

List<Map<String, dynamic>> _mapList(
  Map<String, dynamic> map,
  String camel, [
  String? pascal,
]) {
  final v = _pick(map, camel, pascal);
  if (v is List) {
    return [
      for (final item in v)
        if (item is Map) Map<String, dynamic>.from(item),
    ];
  }
  return const [];
}

List<String> _stringList(
  Map<String, dynamic> map,
  String camel, [
  String? pascal,
]) {
  final v = _pick(map, camel, pascal);
  if (v is List) {
    return [
      for (final item in v)
        if (_unwrapString(item) case final s? when s.isNotEmpty) s,
    ];
  }
  return const [];
}

Map<String, dynamic> _unwrapPayload(Map<String, dynamic>? raw) {
  if (raw == null) return const {};
  final inner = _pick(raw, 'value') ?? _pick(raw, 'result');
  if (inner is Map) return Map<String, dynamic>.from(inner);
  return raw;
}

int _unwrapInt(Map<String, dynamic>? raw, {int fallback = 0}) {
  if (raw == null) return fallback;
  final inner =
      _pick(raw, 'value') ?? _pick(raw, 'count') ?? _pick(raw, 'cleared');
  if (inner is int) return inner;
  if (inner is num) return inner.toInt();
  if (inner is String) return int.tryParse(inner) ?? fallback;
  return fallback;
}

({String? defaultModelId, List<ModelChoice> models}) _parseModelCatalog(
  Map<String, dynamic> json,
) {
  final rawModels = _pick(json, 'models');
  if (rawModels is Map) {
    final map = Map<String, dynamic>.from(rawModels);
    final defaultId =
        _strOrNull(map, 'defaultModelId') ?? _strOrNull(map, 'defaultModel');
    final rawOptions = _mapList(map, 'options');
    final options = rawOptions.isNotEmpty
        ? rawOptions
        : _mapList(map, 'models');
    final parsed = List<ModelChoice>.unmodifiable([
      for (final m in options) _parseModelChoice(m),
    ]);
    var resolvedDefault = defaultId;
    if (resolvedDefault == null) {
      for (final raw in options) {
        if (_bool(raw, 'isDefault')) {
          resolvedDefault = _strOrNull(raw, 'id');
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
  final id = _str(m, 'id');
  final label =
      _strOrNull(m, 'displayName') ??
      _strOrNull(m, 'label') ??
      _strOrNull(m, 'name') ??
      id;
  final provider = _strOrNull(m, 'provider');
  final icon = _strOrNull(m, 'icon') ?? provider?.toLowerCase();
  final hasReady = _pick(m, 'ready') != null;
  final available = hasReady
      ? _bool(m, 'ready', fallback: true)
      : _bool(m, 'available', fallback: true);
  final hasIsLocal = _pick(m, 'isLocal') != null;
  final local = hasIsLocal
      ? _bool(m, 'isLocal')
      : (_pick(m, 'local') != null ? _bool(m, 'local') : null);

  List<Object?>? abilities;
  final rawAbilities = _pick(m, 'abilities');
  if (rawAbilities is List) {
    abilities = rawAbilities;
  } else {
    final inferred = <String>[
      if (_bool(m, 'supportsTools')) 'tools',
      if (_bool(m, 'supportsVision')) 'vision',
      if (_bool(m, 'supportsVoice')) 'voice',
    ];
    if (inferred.isNotEmpty) {
      abilities = inferred;
    }
  }

  final normalized = <String, dynamic>{
    'id': id,
    'label': label,
    'available': available,
    'provider': ?provider,
    'icon': ?icon,
    'note': ?_strOrNull(m, 'note'),
    'local': ?local,
    if (_pick(m, 'installable') != null) 'installable': _bool(m, 'installable'),
    if (_pick(m, 'tooBig') != null) 'tooBig': _bool(m, 'tooBig'),
    if (_pick(m, 'downloading') != null) 'downloading': _bool(m, 'downloading'),
    if (_pick(m, 'progress') case final num prog) 'progress': prog.toDouble(),
    'abilities': ?abilities,
  };
  return ModelChoice.fromJson(normalized);
}

/// Kind of conversation in the unified Chat workspace.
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
    final value = '${raw ?? ''}'.trim().toLowerCase();
    return switch (value) {
      'directperson' ||
      'dm' ||
      'direct' ||
      'friend' ||
      'human' => ChatThreadKind.dm,
      'sharedroom' || 'room' || 'group' => ChatThreadKind.room,
      'directassistant' || 'squad' || 'ino' => ChatThreadKind.ino,
      _ => ChatThreadKind.ino,
    };
  }
}

/// Kind of entry in a conversation timeline.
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
    final value = '${raw ?? ''}'.trim().toLowerCase().replaceAll('-', '_');
    return switch (value) {
      'call_summary' || 'callsummary' || 'call' => ChatEntryKind.callSummary,
      'system' || 'notice' => ChatEntryKind.system,
      'tool' => ChatEntryKind.tool,
      'artifact' => ChatEntryKind.artifact,
      _ => ChatEntryKind.message,
    };
  }
}

/// Current generation state of a thread.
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
    final value = '${raw ?? ''}'.trim().toLowerCase();
    return switch (value) {
      'running' || 'thinking' || 'working' => ChatRunStatus.running,
      'streaming' => ChatRunStatus.streaming,
      'failed' || 'error' => ChatRunStatus.failed,
      _ => ChatRunStatus.idle,
    };
  }

  bool get isBusy =>
      this == ChatRunStatus.running || this == ChatRunStatus.streaming;
}

/// One thread summary on the Chat sidebar shelf (mirrors C# `ChatThreadSummaryDto`).
final class ChatShelfThreadDto {
  const ChatShelfThreadDto({
    required this.threadId,
    required this.kind,
    required this.title,
    this.subtitle,
    this.preview,
    this.unreadCount = 0,
    this.pinned = false,
    this.favourite = false,
    this.archived = false,
    this.isMain = false,
    this.isHost = true,
    this.working = false,
    this.canCall = true,
    this.online = false,
    this.inCall = false,
    this.activeCallRoomId,
    this.trustPosture,
    this.hostBrainId,
    this.folder,
    this.peerHandle,
    this.peerAccount,
    this.updatedAt,
    this.activeModel,
    this.activeModelLabel,
    this.memberCount = 0,
    bool? includeIno,
  }) : includeIno = includeIno ?? (kind == ChatThreadKind.ino);

  factory ChatShelfThreadDto.fromJson(Map<String, dynamic> json) {
    final id =
        _strOrNull(json, 'id') ??
        _strOrNull(json, 'threadId') ??
        _str(json, 'conversationId');
    final kind = ChatThreadKind.parse(_pick(json, 'kind'));
    final isMain = _bool(json, 'isMain') || id == 'main';
    final defaultTitle = switch (kind) {
      ChatThreadKind.ino => isMain ? 'Ino' : 'New chat',
      ChatThreadKind.dm => _strOrNull(json, 'peerHandle') ?? 'Direct message',
      ChatThreadKind.room => 'Room',
    };
    final activeCallRoomId = _strOrNull(json, 'activeCallRoomId');
    final pinned = _bool(json, 'isPinned') || _bool(json, 'pinned') || isMain;
    final favourite =
        _bool(json, 'isFavourite') ||
        _bool(json, 'favourite') ||
        _bool(json, 'favorite');
    return ChatShelfThreadDto(
      threadId: id,
      kind: kind,
      title:
          _strOrNull(json, 'title') ?? _strOrNull(json, 'name') ?? defaultTitle,
      subtitle: _strOrNull(json, 'subtitle') ?? _strOrNull(json, 'statusText'),
      preview:
          _strOrNull(json, 'preview') ?? _strOrNull(json, 'lastMessagePreview'),
      unreadCount: _int(json, 'unreadCount', fallback: _int(json, 'unread')),
      pinned: pinned,
      favourite: favourite,
      archived: _bool(json, 'archived'),
      isMain: isMain,
      isHost: _bool(json, 'isHost', fallback: true),
      working: _bool(json, 'working'),
      canCall: _bool(json, 'canCall', fallback: true),
      online: _bool(json, 'online') || _bool(json, 'isOnline'),
      inCall:
          _bool(json, 'inCall') ||
          (activeCallRoomId != null && activeCallRoomId.isNotEmpty),
      activeCallRoomId: activeCallRoomId,
      trustPosture: _strOrNull(json, 'trustPosture'),
      hostBrainId: _strOrNull(json, 'hostBrainId'),
      folder: _strOrNull(json, 'folder'),
      peerHandle: _strOrNull(
        json,
        'peerHandle',
      )?.replaceFirst(RegExp(r'^@+'), ''),
      peerAccount: _strOrNull(json, 'peerAccount'),
      updatedAt:
          _dateOrNull(json, 'updatedAt') ?? _dateOrNull(json, 'lastActivityAt'),
      activeModel:
          _strOrNull(json, 'modelChoice') ??
          _strOrNull(json, 'activeModel') ??
          _strOrNull(json, 'model'),
      activeModelLabel: _strOrNull(json, 'activeModelLabel'),
      memberCount: _int(json, 'memberCount'),
      includeIno: _bool(
        json,
        'includeIno',
        fallback: kind == ChatThreadKind.ino,
      ),
    );
  }

  final String threadId;
  final ChatThreadKind kind;
  final String title;
  final String? subtitle;
  final String? preview;
  final int unreadCount;
  final bool pinned;
  final bool favourite;
  final bool archived;
  final bool isMain;
  final bool isHost;
  final bool working;
  final bool canCall;
  final bool online;
  final bool inCall;
  final String? activeCallRoomId;
  final String? trustPosture;
  final String? hostBrainId;
  final String? folder;
  final String? peerHandle;
  final String? peerAccount;
  final DateTime? updatedAt;
  final String? activeModel;
  final String? activeModelLabel;
  final int memberCount;
  final bool includeIno;

  ChatShelfThreadDto copyWith({
    String? title,
    String? preview,
    int? unreadCount,
    bool? pinned,
    bool? favourite,
    bool? archived,
    bool? working,
    bool? canCall,
    bool? online,
    bool? inCall,
    String? activeCallRoomId,
    String? folder,
    String? activeModel,
    String? activeModelLabel,
    bool? includeIno,
  }) => ChatShelfThreadDto(
    threadId: threadId,
    kind: kind,
    title: title ?? this.title,
    subtitle: subtitle,
    preview: preview ?? this.preview,
    unreadCount: unreadCount ?? this.unreadCount,
    pinned: pinned ?? this.pinned,
    favourite: favourite ?? this.favourite,
    archived: archived ?? this.archived,
    isMain: isMain,
    isHost: isHost,
    working: working ?? this.working,
    canCall: canCall ?? this.canCall,
    online: online ?? this.online,
    inCall: inCall ?? this.inCall,
    activeCallRoomId: activeCallRoomId ?? this.activeCallRoomId,
    trustPosture: trustPosture,
    hostBrainId: hostBrainId,
    folder: folder ?? this.folder,
    peerHandle: peerHandle,
    peerAccount: peerAccount,
    updatedAt: updatedAt,
    activeModel: activeModel ?? this.activeModel,
    activeModelLabel: activeModelLabel ?? this.activeModelLabel,
    memberCount: memberCount,
    includeIno: includeIno ?? this.includeIno,
  );
}

/// Full shelf projection returned by `IChatWorkspace.GetShelf`.
///
/// Supports C# partitioned arrays (`favourites`, `pinned`, `folders`, `today`,
/// `friendsAndRooms`, `archived`) and `models: { defaultModelId, options }`
/// alongside legacy flat `threads` / `models` arrays.
final class ChatShelfDto {
  const ChatShelfDto({
    this.activeThreadId,
    this.defaultModel,
    this.defaultModelLabel,
    this.defaultProviderIcon,
    this.defaultModelAvailable = true,
    this.defaultModelNote,
    this.models = const [],
    this.threads = const [],
    this.folders = const [],
    this.totalUnread = 0,
    this.archivedCount = 0,
    this.pendingFriendRequestCount = 0,
    this.ownHandle = '',
    this.ownDisplayName = '',
    this.favouritesPartition,
    this.pinnedPartition,
    this.todayPartition,
    this.friendsAndRoomsPartition,
    this.archivedPartition,
  });

  factory ChatShelfDto.fromJson(Map<String, dynamic> json) {
    final hasPartitions =
        _pick(json, 'favourites') != null ||
        _pick(json, 'pinned') != null ||
        _pick(json, 'today') != null ||
        _pick(json, 'friendsAndRooms') != null ||
        _pick(json, 'archived') != null;

    final favList = [
      for (final item in _mapList(json, 'favourites'))
        ChatShelfThreadDto.fromJson(item),
    ];
    final pinnedList = [
      for (final item in _mapList(json, 'pinned'))
        ChatShelfThreadDto.fromJson(item),
    ];
    final todayList = [
      for (final item in _mapList(json, 'today'))
        ChatShelfThreadDto.fromJson(item),
    ];
    final friendsRoomsList = [
      for (final item in _mapList(json, 'friendsAndRooms'))
        ChatShelfThreadDto.fromJson(item),
    ];
    final archivedList = [
      for (final item in _mapList(json, 'archived'))
        ChatShelfThreadDto.fromJson(item).copyWith(archived: true),
    ];

    final flatThreads = [
      for (final item in _mapList(json, 'threads'))
        ChatShelfThreadDto.fromJson(item),
    ];

    final combined = <ChatShelfThreadDto>[];
    final seenIds = <String>{};
    void addAllUnique(Iterable<ChatShelfThreadDto> source) {
      for (final t in source) {
        if (t.threadId.isEmpty || !seenIds.add(t.threadId)) continue;
        combined.add(t);
      }
    }

    if (hasPartitions) {
      addAllUnique(pinnedList);
      addAllUnique(friendsRoomsList);
      addAllUnique(todayList);
      addAllUnique(favList);
      addAllUnique(archivedList);
    }
    addAllUnique(flatThreads);

    final catalog = _parseModelCatalog(json);
    final defaultModelId =
        catalog.defaultModelId ??
        _strOrNull(json, 'defaultModel') ??
        _strOrNull(json, 'activeModel');

    ModelChoice? defaultOption;
    if (defaultModelId != null) {
      for (final opt in catalog.models) {
        if (opt.id == defaultModelId) {
          defaultOption = opt;
          break;
        }
      }
    }

    final archivedInList = combined.where((t) => t.archived).length;
    final hasArchivedCount = _pick(json, 'archivedCount') != null;

    return ChatShelfDto(
      activeThreadId: _strOrNull(json, 'activeThreadId'),
      defaultModel: defaultModelId,
      defaultModelLabel:
          _strOrNull(json, 'defaultModelLabel') ??
          _strOrNull(json, 'activeModelLabel') ??
          defaultOption?.label,
      defaultProviderIcon:
          _strOrNull(json, 'defaultProviderIcon') ??
          _strOrNull(json, 'providerIcon') ??
          defaultOption?.icon,
      defaultModelAvailable: _pick(json, 'defaultModelAvailable') != null
          ? _bool(json, 'defaultModelAvailable', fallback: true)
          : (defaultOption?.available ?? true),
      defaultModelNote:
          _strOrNull(json, 'defaultModelNote') ?? defaultOption?.note,
      models: catalog.models,
      threads: List.unmodifiable(combined),
      folders: List.unmodifiable(_stringList(json, 'folders')),
      totalUnread: _int(json, 'totalUnread'),
      archivedCount: hasArchivedCount
          ? _int(json, 'archivedCount')
          : (hasPartitions ? archivedList.length : archivedInList),
      pendingFriendRequestCount: _int(json, 'pendingFriendRequestCount'),
      ownHandle: _str(json, 'ownHandle').replaceFirst(RegExp(r'^@+'), ''),
      ownDisplayName: _str(json, 'ownDisplayName'),
      favouritesPartition: hasPartitions ? List.unmodifiable(favList) : null,
      pinnedPartition: hasPartitions ? List.unmodifiable(pinnedList) : null,
      todayPartition: hasPartitions ? List.unmodifiable(todayList) : null,
      friendsAndRoomsPartition: hasPartitions
          ? List.unmodifiable(friendsRoomsList)
          : null,
      archivedPartition: hasPartitions ? List.unmodifiable(archivedList) : null,
    );
  }

  final String? activeThreadId;
  final String? defaultModel;
  final String? defaultModelLabel;
  final String? defaultProviderIcon;
  final bool defaultModelAvailable;
  final String? defaultModelNote;
  final List<ModelChoice> models;
  final List<ChatShelfThreadDto> threads;
  final List<String> folders;
  final int totalUnread;
  final int archivedCount;
  final int pendingFriendRequestCount;
  final String ownHandle;
  final String ownDisplayName;

  final List<ChatShelfThreadDto>? favouritesPartition;
  final List<ChatShelfThreadDto>? pinnedPartition;
  final List<ChatShelfThreadDto>? todayPartition;
  final List<ChatShelfThreadDto>? friendsAndRoomsPartition;
  final List<ChatShelfThreadDto>? archivedPartition;

  List<ChatShelfThreadDto> get _liveThreads {
    final seen = <String>{};
    final out = <ChatShelfThreadDto>[];
    for (final t in threads) {
      if (t.archived || !seen.add(t.threadId)) continue;
      out.add(t);
    }
    return out;
  }

  /// Main Ino thread (guaranteed single entry).
  ChatShelfThreadDto? get mainInoThread {
    for (final t in _liveThreads) {
      if (t.isMain || t.threadId == 'main') return t;
    }
    return null;
  }

  /// Favourites strip (compact 4-col tiles).
  List<ChatShelfThreadDto> get favourites {
    if (favouritesPartition != null) {
      return [
        for (final t in favouritesPartition!)
          if (!t.archived) t,
      ];
    }
    return [
      for (final t in _liveThreads)
        if (t.favourite) t,
    ];
  }

  /// Pinned Ino threads (`main` always first, never duplicated in `Today`).
  List<ChatShelfThreadDto> get pinnedInoThreads {
    final source =
        pinnedPartition ??
        [
          for (final t in _liveThreads)
            if (t.kind == ChatThreadKind.ino && (t.isMain || t.pinned)) t,
        ];
    final seen = <String>{};
    final list = <ChatShelfThreadDto>[
      for (final t in source)
        if (!t.archived && seen.add(t.threadId)) t,
    ];
    list.sort((a, b) {
      if (a.isMain != b.isMain) return a.isMain ? -1 : 1;
      return (b.updatedAt ?? DateTime(0)).compareTo(a.updatedAt ?? DateTime(0));
    });
    return list;
  }

  /// All active human DMs and group rooms (pinned first).
  List<ChatShelfThreadDto> get friendsAndRooms {
    final source =
        friendsAndRoomsPartition ??
        [
          for (final t in _liveThreads)
            if (t.kind == ChatThreadKind.dm || t.kind == ChatThreadKind.room) t,
        ];
    final seen = <String>{};
    final list = <ChatShelfThreadDto>[
      for (final t in source)
        if (!t.archived && seen.add(t.threadId)) t,
    ];
    list.sort((a, b) {
      if (a.pinned != b.pinned) return a.pinned ? -1 : 1;
      return (b.updatedAt ?? DateTime(0)).compareTo(a.updatedAt ?? DateTime(0));
    });
    return list;
  }

  /// Unpinned Ino sessions under `Today` (strictly excludes `main` and pinned).
  List<ChatShelfThreadDto> get todayInoSessions {
    final pinnedIds = {for (final p in pinnedInoThreads) p.threadId};
    final source =
        todayPartition ??
        [
          for (final t in _liveThreads)
            if (t.kind == ChatThreadKind.ino && !t.isMain && !t.pinned) t,
        ];
    final seen = <String>{};
    return [
      for (final t in source)
        if (!t.archived &&
            !t.isMain &&
            !t.pinned &&
            !pinnedIds.contains(t.threadId) &&
            seen.add(t.threadId))
          t,
    ];
  }

  /// Archived threads for the History surface.
  List<ChatShelfThreadDto> get archivedThreads {
    if (archivedPartition != null) return archivedPartition!;
    return [
      for (final t in threads)
        if (t.archived) t,
    ];
  }
}

/// Seated AI agent descriptor inside a thread (mirrors C# `ChatSeatedAgentDto`).
final class ChatSeatedAgentDto {
  const ChatSeatedAgentDto({
    required this.agentId,
    required this.displayName,
    this.handle = '',
    this.memoryScopeKey,
    this.isLead = false,
    this.model,
  });

  factory ChatSeatedAgentDto.fromJson(Map<String, dynamic> json) =>
      ChatSeatedAgentDto(
        agentId: _str(json, 'agentId'),
        displayName: _strOrNull(json, 'displayName') ?? _str(json, 'agentId'),
        handle: _str(json, 'handle').replaceFirst(RegExp(r'^@+'), ''),
        memoryScopeKey: _strOrNull(json, 'memoryScopeKey'),
        isLead: _bool(json, 'isLead'),
        model: _strOrNull(json, 'model'),
      );

  final String agentId;
  final String displayName;
  final String handle;
  final String? memoryScopeKey;
  final bool isLead;
  final String? model;
}

/// One member's live presence inside a thread (mirrors C# `ChatPresenceMemberDto`).
final class ChatPresenceMemberDto {
  const ChatPresenceMemberDto({
    required this.account,
    required this.displayName,
    this.isOnline = false,
    this.isTyping = false,
    this.isAgent = false,
    this.lastSeenAt,
  });

  factory ChatPresenceMemberDto.fromJson(Map<String, dynamic> json) {
    final account = _str(json, 'account');
    return ChatPresenceMemberDto(
      account: account,
      displayName: _strOrNull(json, 'displayName') ?? account,
      isOnline: _bool(json, 'isOnline') || _bool(json, 'online'),
      isTyping: _bool(json, 'isTyping'),
      isAgent: _bool(json, 'isAgent'),
      lastSeenAt: _dateOrNull(json, 'lastSeenAt'),
    );
  }

  final String account;
  final String displayName;
  final bool isOnline;
  final bool isTyping;
  final bool isAgent;
  final DateTime? lastSeenAt;
}

/// One line inside a structured call transcript.
final class CallTranscriptLineDto {
  const CallTranscriptLineDto({
    required this.speaker,
    required this.text,
    this.timestamp,
  });

  factory CallTranscriptLineDto.fromJson(Map<String, dynamic> json) =>
      CallTranscriptLineDto(
        speaker:
            _strOrNull(json, 'speaker') ??
            _strOrNull(json, 'name') ??
            'Speaker',
        text: _str(json, 'text'),
        timestamp:
            _strOrNull(json, 'at') ??
            _strOrNull(json, 'timestamp') ??
            _strOrNull(json, 'time'),
      );

  final String speaker;
  final String text;
  final String? timestamp;
}

/// Structured call summary embedded inside a `call_summary` timeline entry.
final class CallSummaryDto {
  const CallSummaryDto({
    required this.callId,
    this.mode = 'audio',
    this.durationSeconds = 0,
    this.participantCount = 2,
    this.participants = const [],
    this.toolsUsed = const [],
    this.transcript = const [],
    this.startedAt,
    this.endedAt,
    this.summaryText,
    this.canCallAgain = true,
  });

  factory CallSummaryDto.fromJson(Map<String, dynamic> json) {
    final rawMode = (_strOrNull(json, 'mode') ?? 'audio').toLowerCase();
    final participants = _stringList(json, 'participants');
    final toolsUsed = _stringList(json, 'toolsUsed');
    final transcript = [
      for (final line in _mapList(json, 'transcript'))
        CallTranscriptLineDto.fromJson(line),
    ];
    final hasExplicitCount = _pick(json, 'participantCount') != null;
    return CallSummaryDto(
      callId:
          _strOrNull(json, 'roomId') ??
          _strOrNull(json, 'callId') ??
          _str(json, 'id'),
      mode: rawMode == 'video' ? 'video' : 'audio',
      durationSeconds: _int(
        json,
        'durationSeconds',
        fallback: _int(json, 'durationSec'),
      ),
      participantCount: hasExplicitCount
          ? _int(json, 'participantCount')
          : (participants.isNotEmpty ? participants.length : 2),
      participants: List.unmodifiable(participants),
      toolsUsed: List.unmodifiable(toolsUsed),
      transcript: List.unmodifiable(transcript),
      startedAt: _dateOrNull(json, 'startedAt'),
      endedAt: _dateOrNull(json, 'endedAt'),
      summaryText:
          _strOrNull(json, 'summaryText') ?? _strOrNull(json, 'summary'),
      canCallAgain: _bool(json, 'canCallAgain', fallback: true),
    );
  }

  final String callId;
  final String mode;
  final int durationSeconds;
  final int participantCount;
  final List<String> participants;
  final List<String> toolsUsed;
  final List<CallTranscriptLineDto> transcript;
  final DateTime? startedAt;
  final DateTime? endedAt;
  final String? summaryText;
  final bool canCallAgain;

  String get roomId => callId;
  bool get isVideo => mode == 'video';

  String get formattedDuration {
    if (durationSeconds <= 0) return '0s';
    final hours = durationSeconds ~/ 3600;
    final minutes = (durationSeconds % 3600) ~/ 60;
    final seconds = durationSeconds % 60;
    if (hours > 0) {
      return '${hours}h ${minutes.toString().padLeft(2, '0')}m';
    }
    if (minutes > 0) {
      return '${minutes}m ${seconds.toString().padLeft(2, '0')}s';
    }
    return '${seconds}s';
  }
}

/// File/media attachment on a message entry.
final class ChatAttachmentDto {
  const ChatAttachmentDto({
    required this.id,
    required this.name,
    this.mimeType,
    this.sizeBytes,
    this.url,
  });

  factory ChatAttachmentDto.fromJson(Map<String, dynamic> json) =>
      ChatAttachmentDto(
        id: _str(json, 'id'),
        name: _strOrNull(json, 'name') ?? 'Attachment',
        mimeType: _strOrNull(json, 'mimeType'),
        sizeBytes: _pick(json, 'sizeBytes') == null
            ? null
            : _int(json, 'sizeBytes'),
        url: _strOrNull(json, 'url'),
      );

  final String id;
  final String name;
  final String? mimeType;
  final int? sizeBytes;
  final String? url;
}

/// Reaction pill count on a message entry (supports C# `{ emoji, accounts }` and `{ reaction, count }`).
final class ChatReactionDto {
  const ChatReactionDto({
    required this.reaction,
    required this.count,
    this.accounts = const [],
    this.byMe = false,
  });

  factory ChatReactionDto.fromJson(Map<String, dynamic> json) {
    final accounts = _stringList(json, 'accounts');
    final hasCount = _pick(json, 'count') != null;
    return ChatReactionDto(
      reaction: _strOrNull(json, 'emoji') ?? _str(json, 'reaction'),
      count: hasCount
          ? _int(json, 'count')
          : (accounts.isNotEmpty ? accounts.length : 1),
      accounts: List.unmodifiable(accounts),
      byMe: _bool(json, 'byMe'),
    );
  }

  final String reaction;
  final int count;
  final List<String> accounts;
  final bool byMe;
}

/// One timeline item inside a thread page (mirrors C# `ChatMessageDto`).
final class ChatEntryDto {
  const ChatEntryDto({
    required this.id,
    required this.kind,
    required this.role,
    required this.text,
    this.senderId = '',
    this.senderName = '',
    this.senderHandle,
    this.isSelf = false,
    this.isIno = false,
    this.createdAt,
    this.editedAt,
    this.deleted = false,
    this.modelId,
    this.modelLabel,
    this.providerIcon,
    this.roomOnly = false,
    this.replyToEntryId,
    this.attachments = const [],
    this.reactions = const [],
    this.callSummary,
    this.errorText,
    this.failed = false,
    this.clientMessageId,
    this.optimistic = false,
  });

  factory ChatEntryDto.fromJson(Map<String, dynamic> json) {
    final role = (_strOrNull(json, 'role') ?? 'assistant').toLowerCase();
    final rawSummary = _pick(json, 'callSummary');
    final explicitKind = _pick(json, 'kind');
    final ChatEntryKind kind;
    if (rawSummary is Map || role == 'call_summary') {
      kind = ChatEntryKind.callSummary;
    } else if (explicitKind != null) {
      kind = ChatEntryKind.parse(explicitKind);
    } else if (role == 'system') {
      kind = ChatEntryKind.system;
    } else {
      kind = ChatEntryKind.message;
    }

    final isSelf = _bool(json, 'isSelf', fallback: role == 'user');
    final isIno = _bool(json, 'isIno', fallback: role == 'assistant');
    final authorId = _strOrNull(json, 'authorId') ?? _str(json, 'senderId');
    final authorName =
        _strOrNull(json, 'authorName') ??
        _strOrNull(json, 'senderName') ??
        (isIno ? 'Ino' : (isSelf ? 'You' : ''));

    return ChatEntryDto(
      id: _strOrNull(json, 'entryId') ?? _str(json, 'id'),
      kind: kind,
      role: role,
      text: _strOrNull(json, 'text') ?? _str(json, 'content'),
      senderId: authorId,
      senderName: authorName,
      senderHandle: _strOrNull(
        json,
        'senderHandle',
      )?.replaceFirst(RegExp(r'^@+'), ''),
      isSelf: isSelf,
      isIno: isIno,
      createdAt:
          _dateOrNull(json, 'at') ??
          _dateOrNull(json, 'createdAt') ??
          _dateOrNull(json, 'timestamp'),
      editedAt: _dateOrNull(json, 'editedAt'),
      deleted: _bool(json, 'deleted'),
      modelId: _strOrNull(json, 'modelId') ?? _strOrNull(json, 'model'),
      modelLabel: _strOrNull(json, 'modelLabel'),
      providerIcon: _strOrNull(json, 'providerIcon'),
      roomOnly: _bool(json, 'roomOnly'),
      replyToEntryId: _strOrNull(json, 'replyToEntryId'),
      attachments: List.unmodifiable([
        for (final a in _mapList(json, 'attachments'))
          ChatAttachmentDto.fromJson(a),
      ]),
      reactions: List.unmodifiable([
        for (final r in _mapList(json, 'reactions'))
          ChatReactionDto.fromJson(r),
      ]),
      callSummary: rawSummary is Map
          ? CallSummaryDto.fromJson(Map<String, dynamic>.from(rawSummary))
          : null,
      errorText: _strOrNull(json, 'errorText') ?? _strOrNull(json, 'error'),
      failed: _bool(json, 'failed') || _strOrNull(json, 'errorText') != null,
      clientMessageId: _strOrNull(json, 'clientMessageId'),
    );
  }

  final String id;
  final ChatEntryKind kind;
  final String role;
  final String text;
  final String senderId;
  final String senderName;
  final String? senderHandle;
  final bool isSelf;
  final bool isIno;
  final DateTime? createdAt;
  final DateTime? editedAt;
  final bool deleted;
  final String? modelId;
  final String? modelLabel;
  final String? providerIcon;
  final bool roomOnly;
  final String? replyToEntryId;
  final List<ChatAttachmentDto> attachments;
  final List<ChatReactionDto> reactions;
  final CallSummaryDto? callSummary;
  final String? errorText;
  final bool failed;
  final String? clientMessageId;
  final bool optimistic;
}

/// Live presence snapshot for a thread (supports both member list & summary object).
final class ChatPresenceDto {
  const ChatPresenceDto({
    required this.threadId,
    this.members = const [],
    this.onlineCount = 0,
    this.typingNames = const [],
    this.inCall = false,
    this.callParticipantCount = 0,
    this.activeRoomId,
    this.statusText,
  });

  factory ChatPresenceDto.fromMembers(
    String threadId,
    List<ChatPresenceMemberDto> members,
  ) {
    final onlineHumans = members.where((m) => m.isOnline && !m.isAgent).length;
    final onlineAny = members.where((m) => m.isOnline).length;
    final typing = [
      for (final m in members)
        if (m.isTyping) m.displayName,
    ];
    return ChatPresenceDto(
      threadId: threadId,
      members: List.unmodifiable(members),
      onlineCount: onlineHumans > 0 ? onlineHumans : onlineAny,
      typingNames: List.unmodifiable(typing),
    );
  }

  factory ChatPresenceDto.fromJson(
    Map<String, dynamic> json, {
    String fallbackThreadId = '',
  }) {
    final rawMembers = _mapList(json, 'members');
    if (rawMembers.isNotEmpty) {
      return ChatPresenceDto.fromMembers(
        _strOrNull(json, 'threadId') ?? fallbackThreadId,
        [for (final m in rawMembers) ChatPresenceMemberDto.fromJson(m)],
      );
    }
    return ChatPresenceDto(
      threadId: _strOrNull(json, 'threadId') ?? fallbackThreadId,
      onlineCount: _int(json, 'onlineCount'),
      typingNames: List.unmodifiable(_stringList(json, 'typingNames')),
      inCall: _bool(json, 'inCall'),
      callParticipantCount: _int(json, 'callParticipantCount'),
      activeRoomId: _strOrNull(json, 'activeRoomId'),
      statusText: _strOrNull(json, 'statusText'),
    );
  }

  final String threadId;
  final List<ChatPresenceMemberDto> members;
  final int onlineCount;
  final List<String> typingNames;
  final bool inCall;
  final int callParticipantCount;
  final String? activeRoomId;
  final String? statusText;
}

/// Full thread page returned by `IChatWorkspace.GetThread`.
final class ChatThreadPageDto {
  const ChatThreadPageDto({
    required this.thread,
    this.entries = const [],
    this.revision = 0,
    this.hasActiveRun = false,
    this.activeRunId,
    this.blocked = false,
    this.blockedReason,
    this.runStatus = ChatRunStatus.idle,
    this.activeModel,
    this.activeModelLabel,
    this.activeProviderIcon,
    this.activeModelAvailable = true,
    this.activeModelNote,
    this.models = const [],
    this.seatedAgents = const [],
    this.canCall = true,
    this.canInvite = false,
    this.canRename = true,
    this.canArchive = true,
    this.canLeave = false,
    this.presence,
  });

  factory ChatThreadPageDto.fromJson(Map<String, dynamic> json) {
    final rawThread = _pick(json, 'thread');
    final thread = rawThread is Map
        ? ChatShelfThreadDto.fromJson(Map<String, dynamic>.from(rawThread))
        : ChatShelfThreadDto.fromJson(json);

    // C# sends `messages`; fallback to `entries`.
    final rawMessages = _mapList(json, 'messages');
    final rawEntries = rawMessages.isNotEmpty
        ? rawMessages
        : _mapList(json, 'entries');

    final hasActiveRun = _bool(json, 'hasActiveRun');
    final rawRunStatus = _pick(json, 'runStatus');
    final runStatus = rawRunStatus != null
        ? ChatRunStatus.parse(rawRunStatus)
        : (hasActiveRun ? ChatRunStatus.running : ChatRunStatus.idle);

    // C# sends `presence` as a List<ChatPresenceMemberDto>; legacy sends a Map.
    final rawPresence = _pick(json, 'presence');
    ChatPresenceDto? presence;
    if (rawPresence is List) {
      final members = [
        for (final item in rawPresence)
          if (item is Map)
            ChatPresenceMemberDto.fromJson(Map<String, dynamic>.from(item)),
      ];
      presence = ChatPresenceDto.fromMembers(thread.threadId, members);
    } else if (rawPresence is Map) {
      presence = ChatPresenceDto.fromJson(
        Map<String, dynamic>.from(rawPresence),
        fallbackThreadId: thread.threadId,
      );
    }

    final catalog = _parseModelCatalog(json);
    final activeModelId =
        _strOrNull(json, 'activeModelId') ??
        _strOrNull(json, 'activeModel') ??
        _strOrNull(json, 'model') ??
        catalog.defaultModelId ??
        thread.activeModel;

    return ChatThreadPageDto(
      thread: thread,
      entries: List.unmodifiable([
        for (final e in rawEntries) ChatEntryDto.fromJson(e),
      ]),
      revision: _int(json, 'revision'),
      hasActiveRun: hasActiveRun || runStatus.isBusy,
      activeRunId: _strOrNull(json, 'activeRunId'),
      blocked: _bool(json, 'blocked'),
      blockedReason: _strOrNull(json, 'blockedReason'),
      runStatus: runStatus,
      activeModel: activeModelId,
      activeModelLabel:
          _strOrNull(json, 'activeModelLabel') ?? thread.activeModelLabel,
      activeProviderIcon: _strOrNull(json, 'activeProviderIcon'),
      activeModelAvailable: _bool(json, 'activeModelAvailable', fallback: true),
      activeModelNote: _strOrNull(json, 'activeModelNote'),
      models: catalog.models,
      seatedAgents: List.unmodifiable([
        for (final a in _mapList(json, 'seatedAgents'))
          ChatSeatedAgentDto.fromJson(a),
      ]),
      canCall: _bool(json, 'canCall', fallback: thread.canCall),
      canInvite: _bool(
        json,
        'canInvite',
        fallback: thread.kind == ChatThreadKind.room,
      ),
      canRename: _bool(json, 'canRename', fallback: !thread.isMain),
      canArchive: _bool(
        json,
        'canArchive',
        fallback: thread.kind == ChatThreadKind.ino && !thread.isMain,
      ),
      canLeave: _bool(
        json,
        'canLeave',
        fallback: thread.kind == ChatThreadKind.room,
      ),
      presence: presence,
    );
  }

  final ChatShelfThreadDto thread;
  final List<ChatEntryDto> entries;
  final int revision;
  final bool hasActiveRun;
  final String? activeRunId;
  final bool blocked;
  final String? blockedReason;
  final ChatRunStatus runStatus;
  final String? activeModel;
  final String? activeModelLabel;
  final String? activeProviderIcon;
  final bool activeModelAvailable;
  final String? activeModelNote;
  final List<ModelChoice> models;
  final List<ChatSeatedAgentDto> seatedAgents;
  final bool canCall;
  final bool canInvite;
  final bool canRename;
  final bool canArchive;
  final bool canLeave;
  final ChatPresenceDto? presence;

  List<ChatPresenceMemberDto> get presenceMembers =>
      presence?.members ?? const [];

  ChatThreadPageDto copyWith({
    ChatShelfThreadDto? thread,
    List<ChatEntryDto>? entries,
    int? revision,
    bool? hasActiveRun,
    ChatRunStatus? runStatus,
    String? activeModel,
    String? activeModelLabel,
    String? activeProviderIcon,
    bool? activeModelAvailable,
    String? activeModelNote,
    List<ModelChoice>? models,
    ChatPresenceDto? presence,
  }) => ChatThreadPageDto(
    thread: thread ?? this.thread,
    entries: entries ?? this.entries,
    revision: revision ?? this.revision,
    hasActiveRun: hasActiveRun ?? this.hasActiveRun,
    activeRunId: activeRunId,
    blocked: blocked,
    blockedReason: blockedReason,
    runStatus: runStatus ?? this.runStatus,
    activeModel: activeModel ?? this.activeModel,
    activeModelLabel: activeModelLabel ?? this.activeModelLabel,
    activeProviderIcon: activeProviderIcon ?? this.activeProviderIcon,
    activeModelAvailable: activeModelAvailable ?? this.activeModelAvailable,
    activeModelNote: activeModelNote ?? this.activeModelNote,
    models: models ?? this.models,
    seatedAgents: seatedAgents,
    canCall: canCall,
    canInvite: canInvite,
    canRename: canRename,
    canArchive: canArchive,
    canLeave: canLeave,
    presence: presence ?? this.presence,
  );
}

/// Typed client contract for the headless `chat.workspace` neuron (`IChatWorkspace`).
abstract interface class ChatWorkspaceClient {
  Future<ChatShelfDto> getShelf({bool includeArchived = false});
  Future<ChatThreadPageDto> getThread(String threadId, {int sinceRevision = 0});
  Future<ChatPresenceDto> getPresence(String threadId);
  Future<ChatEntryDto?> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  });
  Future<void> editMessage(String threadId, String entryId, String text);
  Future<void> deleteMessage(String threadId, String entryId);
  Future<void> reactMessage(String threadId, String entryId, String reaction);
  Future<void> stopRun(String threadId);
  Future<void> regenerateReply(String threadId, String replyEntryId);
  Future<ChatShelfThreadDto> createInoSession({String? title, String? model});
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle);
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  });
  Future<void> openThread(String threadId);
  Future<void> renameThread(String threadId, String title);
  Future<void> archiveThread(String threadId);
  Future<void> restoreThread(String threadId);
  Future<int> clearTodaySessions();
  Future<void> setFavourite(String threadId, bool favourite);
  Future<void> setPinned(String threadId, bool pinned);
  Future<void> setFolder(String threadId, String? folder);
  Future<void> markRead(String threadId, int revision);
  Future<void> leaveThread(String threadId);
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  });
  Future<void> setTyping(String threadId, bool isTyping);
  Future<void> heartbeatPresence(String threadId);

  Stream<Map<String, dynamic>> watchShelfChanges();
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId);
  Stream<Map<String, dynamic>> watchTextDelta(String threadId);
  Stream<Map<String, dynamic>> watchTyping(String threadId);
}

/// Live [ChatWorkspaceClient] backed by [BrainSessionController] gRPC-Web RPCs and signals.
final class BrainChatWorkspaceClient implements ChatWorkspaceClient {
  BrainChatWorkspaceClient({required this.session});

  static const String neuronContract = 'chat.workspace';
  static const String neuronKey = 'default';
  static const String shelfChangedSignal = 'chat.shelf.changed';

  static const String conversationContract = 'conversation';
  static const String conversationChangedSignal = 'conversation.changed';
  static const String conversationTextDeltaSignal = 'conversation.text-delta';
  static const String conversationTypingSignal = 'conversation.typing';

  /// Formats the conversation grain key (`conversations/$threadId`) which
  /// [BrainSessionController.watchSignal] prefixes with `{brainId}/`.
  static String conversationKey(String threadId) {
    final clean = threadId.trim();
    if (clean.startsWith('conversations/')) return clean;
    return 'conversations/$clean';
  }

  final BrainSessionController session;

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'GetShelf',
      [includeArchived],
    );
    if (raw == null) return const ChatShelfDto();
    return ChatShelfDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'GetThread',
      [threadId.trim(), sinceRevision],
    );
    if (raw == null) {
      return ChatThreadPageDto(
        thread: ChatShelfThreadDto(
          threadId: threadId.trim(),
          kind: ChatThreadKind.ino,
          title: threadId.trim() == 'main' ? 'Ino' : 'Chat',
          isMain: threadId.trim() == 'main',
        ),
      );
    }
    return ChatThreadPageDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<ChatPresenceDto> getPresence(String threadId) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'GetPresence',
      [threadId.trim()],
    );
    if (raw == null) return ChatPresenceDto(threadId: threadId.trim());
    final value = _pick(raw, 'value');
    if (value is List) {
      return ChatPresenceDto.fromMembers(threadId.trim(), [
        for (final item in value)
          if (item is Map)
            ChatPresenceMemberDto.fromJson(Map<String, dynamic>.from(item)),
      ]);
    }
    return ChatPresenceDto.fromJson(
      _unwrapPayload(raw),
      fallbackThreadId: threadId.trim(),
    );
  }

  @override
  Future<ChatEntryDto?> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  }) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'SendMessage',
      [
        threadId.trim(),
        text,
        model,
        attachments,
        clientMessageId,
        replyToEntryId,
      ],
    );
    if (raw == null) return null;
    final payload = _unwrapPayload(raw);
    if (payload.isEmpty) return null;
    return ChatEntryDto.fromJson(payload);
  }

  @override
  Future<void> editMessage(String threadId, String entryId, String text) async {
    await session.callNeuron(neuronContract, neuronKey, 'EditMessage', [
      threadId.trim(),
      entryId.trim(),
      text,
    ]);
  }

  @override
  Future<void> deleteMessage(String threadId, String entryId) async {
    await session.callNeuron(neuronContract, neuronKey, 'DeleteMessage', [
      threadId.trim(),
      entryId.trim(),
    ]);
  }

  @override
  Future<void> reactMessage(
    String threadId,
    String entryId,
    String reaction,
  ) async {
    await session.callNeuron(neuronContract, neuronKey, 'ReactMessage', [
      threadId.trim(),
      entryId.trim(),
      reaction,
    ]);
  }

  @override
  Future<void> stopRun(String threadId) async {
    await session.callNeuron(neuronContract, neuronKey, 'StopRun', [
      threadId.trim(),
    ]);
  }

  @override
  Future<void> regenerateReply(String threadId, String replyEntryId) async {
    await session.callNeuron(neuronContract, neuronKey, 'RegenerateReply', [
      threadId.trim(),
      replyEntryId.trim(),
    ]);
  }

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'CreateInoSession',
      [title, model],
    );
    return ChatShelfThreadDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'CreateDm',
      [peerAccountOrHandle.trim()],
    );
    return ChatShelfThreadDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  }) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'CreateRoom',
      [title.trim(), memberAccounts, includeIno],
    );
    return ChatShelfThreadDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<void> openThread(String threadId) async {
    await session.callNeuron(neuronContract, neuronKey, 'OpenThread', [
      threadId.trim(),
    ]);
  }

  @override
  Future<void> renameThread(String threadId, String title) async {
    await session.callNeuron(neuronContract, neuronKey, 'RenameThread', [
      threadId.trim(),
      title.trim(),
    ]);
  }

  @override
  Future<void> archiveThread(String threadId) async {
    await session.callNeuron(neuronContract, neuronKey, 'ArchiveThread', [
      threadId.trim(),
    ]);
  }

  @override
  Future<void> restoreThread(String threadId) async {
    await session.callNeuron(neuronContract, neuronKey, 'RestoreThread', [
      threadId.trim(),
    ]);
  }

  @override
  Future<int> clearTodaySessions() async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'ClearTodaySessions',
      const [],
    );
    return _unwrapInt(raw);
  }

  @override
  Future<void> setFavourite(String threadId, bool favourite) async {
    await session.callNeuron(neuronContract, neuronKey, 'SetFavourite', [
      threadId.trim(),
      favourite,
    ]);
  }

  @override
  Future<void> setPinned(String threadId, bool pinned) async {
    await session.callNeuron(neuronContract, neuronKey, 'SetPinned', [
      threadId.trim(),
      pinned,
    ]);
  }

  @override
  Future<void> setFolder(String threadId, String? folder) async {
    await session.callNeuron(neuronContract, neuronKey, 'SetFolder', [
      threadId.trim(),
      folder,
    ]);
  }

  @override
  Future<void> markRead(String threadId, int revision) async {
    await session.callNeuron(neuronContract, neuronKey, 'MarkRead', [
      threadId.trim(),
      revision,
    ]);
  }

  @override
  Future<void> leaveThread(String threadId) async {
    await session.callNeuron(neuronContract, neuronKey, 'LeaveThread', [
      threadId.trim(),
    ]);
  }

  @override
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  }) async {
    await session.callNeuron(neuronContract, neuronKey, 'SelectModel', [
      threadId.trim(),
      model.trim(),
      makeDefault,
    ]);
  }

  @override
  Future<void> setTyping(String threadId, bool isTyping) async {
    await session.callNeuron(neuronContract, neuronKey, 'SetTyping', [
      threadId.trim(),
      isTyping,
    ]);
  }

  @override
  Future<void> heartbeatPresence(String threadId) async {
    await session.callNeuron(neuronContract, neuronKey, 'HeartbeatPresence', [
      threadId.trim(),
    ]);
  }

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() =>
      session.watchSignal(neuronContract, neuronKey, shelfChangedSignal);

  @override
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId) =>
      session.watchSignal(
        conversationContract,
        conversationKey(threadId),
        conversationChangedSignal,
      );

  @override
  Stream<Map<String, dynamic>> watchTextDelta(String threadId) =>
      session.watchSignal(
        conversationContract,
        conversationKey(threadId),
        conversationTextDeltaSignal,
      );

  @override
  Stream<Map<String, dynamic>> watchTyping(String threadId) =>
      session.watchSignal(
        conversationContract,
        conversationKey(threadId),
        conversationTypingSignal,
      );
}
