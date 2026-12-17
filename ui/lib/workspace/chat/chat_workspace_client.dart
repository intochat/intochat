import 'dart:async';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../src/composition/brain_session_controller.dart';
import '../shared/json_map_reader.dart';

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
    return switch ('${raw ?? ''}'.trim().toLowerCase().replaceAll('-', '_')) {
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
    this.activeCallHostBrainId,
    this.threadRef,
    this.trustPosture,
    this.hostBrainId,
    this.folder,
    this.peerHandle,
    this.peerAccount,
    this.updatedAt,
    this.activeModel,
    this.activeModelLabel,
    this.memberCount = 0,
    this.avatarUrl,
    bool? includeIno,
  }) : includeIno = includeIno ?? (kind == ChatThreadKind.ino);

  factory ChatShelfThreadDto.fromJson(Map<String, dynamic> json) {
    final id =
        jsonStrOrNull(json, 'id') ??
        jsonStrOrNull(json, 'threadId') ??
        jsonStr(json, 'conversationId');
    final kind = ChatThreadKind.parse(pickJson(json, 'kind'));
    final isMain = jsonBool(json, 'isMain') || id == 'main';
    final defaultTitle = switch (kind) {
      ChatThreadKind.ino => isMain ? 'Ino' : 'New chat',
      ChatThreadKind.dm =>
        jsonStrOrNull(json, 'peerHandle') ?? 'Direct message',
      ChatThreadKind.room => 'Room',
    };
    final activeCallRoomId = jsonStrOrNull(json, 'activeCallRoomId');
    return ChatShelfThreadDto(
      threadId: id,
      kind: kind,
      title:
          jsonStrOrNull(json, 'title') ??
          jsonStrOrNull(json, 'name') ??
          defaultTitle,
      subtitle:
          jsonStrOrNull(json, 'subtitle') ?? jsonStrOrNull(json, 'statusText'),
      preview:
          jsonStrOrNull(json, 'preview') ??
          jsonStrOrNull(json, 'lastMessagePreview'),
      unreadCount: jsonInt(
        json,
        'unreadCount',
        fallback: jsonInt(json, 'unread'),
      ),
      pinned: jsonBool(json, 'isPinned') || jsonBool(json, 'pinned'),
      favourite:
          jsonBool(json, 'isFavourite') ||
          jsonBool(json, 'favourite') ||
          jsonBool(json, 'favorite'),
      archived: jsonBool(json, 'archived'),
      isMain: isMain,
      isHost: jsonBool(json, 'isHost', fallback: true),
      working: jsonBool(json, 'working'),
      canCall: jsonBool(json, 'canCall', fallback: true),
      online: jsonBool(json, 'online') || jsonBool(json, 'isOnline'),
      inCall:
          jsonBool(json, 'inCall') ||
          (activeCallRoomId != null && activeCallRoomId.isNotEmpty),
      activeCallRoomId: activeCallRoomId,
      activeCallHostBrainId: jsonStrOrNull(json, 'activeCallHostBrainId'),
      threadRef: jsonStrOrNull(json, 'thread'),
      trustPosture: jsonStrOrNull(json, 'trustPosture'),
      hostBrainId: jsonStrOrNull(json, 'hostBrainId'),
      folder: jsonStrOrNull(json, 'folder'),
      peerHandle: jsonStrOrNull(
        json,
        'peerHandle',
      )?.replaceFirst(RegExp(r'^@+'), ''),
      peerAccount: jsonStrOrNull(json, 'peerAccount'),
      updatedAt:
          jsonDateOrNull(json, 'updatedAt') ??
          jsonDateOrNull(json, 'lastActivityAt'),
      activeModel:
          jsonStrOrNull(json, 'modelChoice') ??
          jsonStrOrNull(json, 'activeModel') ??
          jsonStrOrNull(json, 'model'),
      activeModelLabel: jsonStrOrNull(json, 'activeModelLabel'),
      memberCount: jsonInt(json, 'memberCount'),
      avatarUrl: jsonStrOrNull(json, 'avatarUrl'),
      includeIno: jsonBool(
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

  /// The brain that hosts the call the thread is in; a call is hosted by whoever started it,
  /// which is not always the brain that hosts the thread.
  final String? activeCallHostBrainId;

  /// The thread's canonical identity ("host|conversations/id"), the one value every path parses.
  final String? threadRef;
  final String? trustPosture;
  final String? hostBrainId;
  final String? folder;
  final String? peerHandle;
  final String? peerAccount;
  final DateTime? updatedAt;
  final String? activeModel;
  final String? activeModelLabel;
  final int memberCount;
  final String? avatarUrl;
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
    String? activeCallHostBrainId,
    String? threadRef,
    String? folder,
    String? activeModel,
    String? activeModelLabel,
    String? avatarUrl,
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
    activeCallHostBrainId: activeCallHostBrainId ?? this.activeCallHostBrainId,
    threadRef: threadRef ?? this.threadRef,
    trustPosture: trustPosture,
    hostBrainId: hostBrainId,
    folder: folder ?? this.folder,
    peerHandle: peerHandle,
    peerAccount: peerAccount,
    updatedAt: updatedAt,
    activeModel: activeModel ?? this.activeModel,
    activeModelLabel: activeModelLabel ?? this.activeModelLabel,
    memberCount: memberCount,
    avatarUrl: avatarUrl ?? this.avatarUrl,
    includeIno: includeIno ?? this.includeIno,
  );
}

/// One contact in the unified Chat roster (`@ino` or confirmed human friend, mirrors C# `ChatContactDto`).
final class ChatContactDto {
  const ChatContactDto({
    required this.contactId,
    required this.handle,
    required this.displayName,
    this.isAgent = false,
    this.account,
    this.brainId,
    this.directThreadId,
    this.canCall = true,
    this.avatarUrl,
  });

  factory ChatContactDto.fromJson(Map<String, dynamic> json) => ChatContactDto(
    contactId: jsonStr(json, 'contactId'),
    handle: jsonStr(json, 'handle'),
    displayName: jsonStrOrNull(json, 'displayName') ?? jsonStr(json, 'handle'),
    isAgent: jsonBool(json, 'isAgent'),
    account: jsonStrOrNull(json, 'account'),
    brainId: jsonStrOrNull(json, 'brainId'),
    directThreadId: jsonStrOrNull(json, 'directThreadId'),
    canCall: jsonBool(json, 'canCall', fallback: true),
    avatarUrl: jsonStrOrNull(json, 'avatarUrl'),
  );

  final String contactId;
  final String handle;
  final String displayName;
  final bool isAgent;
  final String? account;
  final String? brainId;
  final String? directThreadId;
  final bool canCall;
  final String? avatarUrl;
}

/// One attachment on a chat timeline entry (mirrors C# `AttachmentRef`).
final class ChatAttachmentDto {
  const ChatAttachmentDto({
    required this.id,
    required this.kind,
    required this.fileName,
    required this.mediaType,
    required this.sizeBytes,
    required this.url,
    this.durationMs,
    this.transcript,
  });

  factory ChatAttachmentDto.fromJson(Map<String, dynamic> json) =>
      ChatAttachmentDto(
        id: jsonStr(json, 'id'),
        kind: jsonStrOrNull(json, 'kind') ?? 'file',
        fileName: jsonStrOrNull(json, 'fileName') ?? 'attachment',
        mediaType:
            jsonStrOrNull(json, 'mediaType') ?? 'application/octet-stream',
        sizeBytes: jsonInt(json, 'sizeBytes'),
        url: jsonStrOrNull(json, 'url') ?? '',
        durationMs: pickJson(json, 'durationMs') is num
            ? jsonInt(json, 'durationMs')
            : null,
        transcript: jsonStrOrNull(json, 'transcript'),
      );

  Map<String, dynamic> toJson() => {
    'id': id,
    'kind': kind,
    'fileName': fileName,
    'mediaType': mediaType,
    'sizeBytes': sizeBytes,
    'url': url,
    if (durationMs != null) 'durationMs': durationMs,
    if (transcript != null) 'transcript': transcript,
  };

  final String id;
  final String kind;
  final String fileName;
  final String mediaType;
  final int sizeBytes;
  final String url;
  final int? durationMs;
  final String? transcript;
}

/// Full shelf projection returned by `IChatWorkspace.GetShelf`.
///
/// Server responses are already partitioned & sorted by `ChatWorkspaceDomain.BuildShelf`.
/// Test fixtures passing a flat `threads` list derive partitions lazily.
final class ChatShelfDto {
  const ChatShelfDto({
    this.activeThreadId,
    this.defaultModel,
    this.defaultModelLabel,
    this.defaultProviderIcon,
    this.defaultModelAvailable = true,
    this.models = const [],
    this.threads = const [],
    this.folders = const [],
    this.totalUnread = 0,
    this.archivedCount = 0,
    this.pendingFriendRequestCount = 0,
    this.ownHandle = '',
    this.ownDisplayName = '',
    this.contacts = const [],
  }) : _favourites = null,
       _pinned = null,
       _today = null,
       _friendsAndRooms = null,
       _archived = null;

  const ChatShelfDto._partitioned(
    this._favourites,
    this._pinned,
    this._today,
    this._friendsAndRooms,
    this._archived, {
    this.activeThreadId,
    this.defaultModel,
    this.defaultModelLabel,
    this.defaultProviderIcon,
    this.defaultModelAvailable = true,
    this.models = const [],
    this.threads = const [],
    this.folders = const [],
    this.totalUnread = 0,
    this.archivedCount = 0,
    this.pendingFriendRequestCount = 0,
    this.ownHandle = '',
    this.ownDisplayName = '',
    this.contacts = const [],
  });

  factory ChatShelfDto.fromJson(Map<String, dynamic> json) {
    final hasPartitions =
        pickJson(json, 'favourites') != null ||
        pickJson(json, 'pinned') != null ||
        pickJson(json, 'today') != null ||
        pickJson(json, 'friendsAndRooms') != null ||
        pickJson(json, 'archived') != null;

    List<ChatShelfThreadDto> parseList(
      String key, {
      bool forceArchived = false,
    }) => List.unmodifiable([
      for (final item in jsonMapList(json, key))
        forceArchived
            ? ChatShelfThreadDto.fromJson(item).copyWith(archived: true)
            : ChatShelfThreadDto.fromJson(item),
    ]);

    final favList = hasPartitions ? parseList('favourites') : null;
    final pinnedList = hasPartitions ? parseList('pinned') : null;
    final todayList = hasPartitions ? parseList('today') : null;
    final friendsRoomsList = hasPartitions
        ? parseList('friendsAndRooms')
        : null;
    final archivedList = hasPartitions
        ? parseList('archived', forceArchived: true)
        : null;
    final flatThreads = parseList('threads');

    final combined = <ChatShelfThreadDto>[];
    final seen = <String>{};
    for (final list in [
      ?pinnedList,
      ?friendsRoomsList,
      ?todayList,
      ?favList,
      ?archivedList,
      flatThreads,
    ]) {
      for (final t in list) {
        if (t.threadId.isNotEmpty && seen.add(t.threadId)) combined.add(t);
      }
    }

    final catalog = _parseModelCatalog(json);
    final defaultModelId =
        catalog.defaultModelId ??
        jsonStrOrNull(json, 'defaultModel') ??
        jsonStrOrNull(json, 'activeModel');
    final defaultOption = defaultModelId == null
        ? null
        : catalog.models.where((o) => o.id == defaultModelId).firstOrNull;

    final contactsList = List<ChatContactDto>.unmodifiable([
      for (final item in jsonMapList(json, 'contacts'))
        ChatContactDto.fromJson(item),
    ]);

    return ChatShelfDto._partitioned(
      favList,
      pinnedList,
      todayList,
      friendsRoomsList,
      archivedList,
      activeThreadId: jsonStrOrNull(json, 'activeThreadId'),
      defaultModel: defaultModelId,
      defaultModelLabel:
          jsonStrOrNull(json, 'defaultModelLabel') ??
          jsonStrOrNull(json, 'activeModelLabel') ??
          defaultOption?.label,
      defaultProviderIcon:
          jsonStrOrNull(json, 'defaultProviderIcon') ??
          jsonStrOrNull(json, 'providerIcon') ??
          defaultOption?.icon,
      defaultModelAvailable: pickJson(json, 'defaultModelAvailable') != null
          ? jsonBool(json, 'defaultModelAvailable', fallback: true)
          : (defaultOption?.available ?? true),
      models: catalog.models,
      threads: List.unmodifiable(combined),
      folders: List.unmodifiable(jsonStringList(json, 'folders')),
      totalUnread: jsonInt(json, 'totalUnread'),
      archivedCount: pickJson(json, 'archivedCount') != null
          ? jsonInt(json, 'archivedCount')
          : (archivedList?.length ?? combined.where((t) => t.archived).length),
      pendingFriendRequestCount: jsonInt(json, 'pendingFriendRequestCount'),
      ownHandle: jsonStr(json, 'ownHandle').replaceFirst(RegExp(r'^@+'), ''),
      ownDisplayName: jsonStr(json, 'ownDisplayName'),
      contacts: contactsList,
    );
  }

  final String? activeThreadId;
  final String? defaultModel;
  final String? defaultModelLabel;
  final String? defaultProviderIcon;
  final bool defaultModelAvailable;
  final List<ModelChoice> models;
  final List<ChatShelfThreadDto> threads;
  final List<String> folders;
  final int totalUnread;
  final int archivedCount;
  final int pendingFriendRequestCount;
  final String ownHandle;
  final String ownDisplayName;
  final List<ChatContactDto> contacts;

  final List<ChatShelfThreadDto>? _favourites;
  final List<ChatShelfThreadDto>? _pinned;
  final List<ChatShelfThreadDto>? _today;
  final List<ChatShelfThreadDto>? _friendsAndRooms;
  final List<ChatShelfThreadDto>? _archived;

  Iterable<ChatShelfThreadDto> get _live => threads.where((t) => !t.archived);

  ChatShelfThreadDto? get mainInoThread =>
      _live.where((t) => t.isMain || t.threadId == 'main').firstOrNull;

  List<ChatShelfThreadDto> get favourites =>
      _favourites ??
      [
        for (final t in _live)
          if (t.favourite) t,
      ];

  List<ChatShelfThreadDto> get pinnedInoThreads =>
      _pinned ??
      [
        for (final t in _live)
          if (t.pinned) t,
      ];

  List<ChatShelfThreadDto> get friendsAndRooms =>
      _friendsAndRooms ??
      [
        for (final t in _live)
          if (!t.pinned &&
              (t.kind == ChatThreadKind.dm || t.kind == ChatThreadKind.room))
            t,
      ];

  List<ChatShelfThreadDto> get todayInoSessions =>
      _today ??
      [
        for (final t in _live)
          if (t.kind == ChatThreadKind.ino && !t.pinned) t,
      ];

  List<ChatShelfThreadDto> get archivedThreads =>
      _archived ??
      [
        for (final t in threads)
          if (t.archived) t,
      ];
}

/// One member's live presence inside a thread (mirrors C# `ChatPresenceMemberDto`).
final class ChatPresenceMemberDto {
  const ChatPresenceMemberDto({
    required this.account,
    required this.displayName,
    this.isOnline = false,
    this.isTyping = false,
    this.isAgent = false,
    this.isSelf = false,
    this.lastSeenAt,
  });

  factory ChatPresenceMemberDto.fromJson(Map<String, dynamic> json) {
    final account = jsonStr(json, 'account');
    return ChatPresenceMemberDto(
      account: account,
      displayName: jsonStrOrNull(json, 'displayName') ?? account,
      isOnline: jsonBool(json, 'isOnline') || jsonBool(json, 'online'),
      isTyping: jsonBool(json, 'isTyping'),
      isAgent: jsonBool(json, 'isAgent'),
      isSelf: jsonBool(json, 'isSelf'),
      lastSeenAt: jsonDateOrNull(json, 'lastSeenAt'),
    );
  }

  final String account;
  final String displayName;
  final bool isOnline;
  final bool isTyping;
  final bool isAgent;
  final bool isSelf;
  final DateTime? lastSeenAt;
}

/// One line inside a structured call transcript.
final class CallTranscriptLineDto {
  const CallTranscriptLineDto({
    required this.speaker,
    required this.text,
    this.timestamp,
    this.speakerId,
  });

  factory CallTranscriptLineDto.fromJson(Map<String, dynamic> json) =>
      CallTranscriptLineDto(
        speaker:
            jsonStrOrNull(json, 'speaker') ??
            jsonStrOrNull(json, 'name') ??
            'Speaker',
        text: jsonStr(json, 'text'),
        timestamp:
            jsonStrOrNull(json, 'at') ??
            jsonStrOrNull(json, 'timestamp') ??
            jsonStrOrNull(json, 'time'),
        speakerId: jsonStrOrNull(json, 'speakerId'),
      );

  final String speaker;
  final String text;
  final String? timestamp;

  /// Stable identity of the speaker (a brain id for calls); the display name is [speaker].
  final String? speakerId;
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
    final rawMode = (jsonStrOrNull(json, 'mode') ?? 'audio').toLowerCase();
    final participants = jsonStringList(json, 'participants');
    return CallSummaryDto(
      callId:
          jsonStrOrNull(json, 'roomId') ??
          jsonStrOrNull(json, 'callId') ??
          jsonStr(json, 'id'),
      mode: rawMode == 'video' ? 'video' : 'audio',
      durationSeconds: jsonInt(
        json,
        'durationSeconds',
        fallback: jsonInt(json, 'durationSec'),
      ),
      participantCount: pickJson(json, 'participantCount') != null
          ? jsonInt(json, 'participantCount')
          : (participants.isNotEmpty ? participants.length : 2),
      participants: List.unmodifiable(participants),
      toolsUsed: List.unmodifiable(jsonStringList(json, 'toolsUsed')),
      transcript: List.unmodifiable([
        for (final line in jsonMapList(json, 'transcript'))
          CallTranscriptLineDto.fromJson(line),
      ]),
      startedAt: jsonDateOrNull(json, 'startedAt'),
      endedAt: jsonDateOrNull(json, 'endedAt'),
      summaryText:
          jsonStrOrNull(json, 'summaryText') ?? jsonStrOrNull(json, 'summary'),
      canCallAgain: jsonBool(json, 'canCallAgain', fallback: true),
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

/// One emoji reaction on a chat timeline entry (mirrors C# `ChatReactionDto`).
final class ChatReactionDto {
  const ChatReactionDto({required this.emoji, this.accounts = const []});

  factory ChatReactionDto.fromJson(Map<String, dynamic> json) =>
      ChatReactionDto(
        emoji: jsonStr(json, 'emoji'),
        accounts: List.unmodifiable(jsonStringList(json, 'accounts')),
      );

  final String emoji;
  final List<String> accounts;
}

/// Per-turn GI observability receipt emitted by `ResonanceContextProvider`
/// (mirrors C# `GiTurnReceipt`).
final class GiTurnReceiptDto {
  const GiTurnReceiptDto({
    this.turnId = '',
    this.timestampUtc,
    this.usedSystemOneFastPath = false,
    this.executionPath = 'system-2-assisted',
    this.decisionGateMode = 'Abstain',
    this.activeVennHeadId,
    this.selectedRoute = 'none',
    this.confidence = 0.0,
    this.gateLatencyMs = 0.0,
    this.wokenZettelCount = 0,
    this.wokenZettelIds = const [],
    this.storedEntityIds = const [],
    this.estimatedTokensOffloaded = 0,
    this.activeSkillIds = const [],
    this.outcomeStatus = 'Pending',
    this.triggeredRecompile = false,
    this.autoCompileVersion = 0,
  });

  factory GiTurnReceiptDto.fromJson(Map<String, dynamic> json) {
    final wokenIds = List<String>.unmodifiable(
      jsonStringList(json, 'wokenZettelIds'),
    );
    return GiTurnReceiptDto(
      turnId: jsonStr(json, 'turnId'),
      timestampUtc: jsonDateOrNull(json, 'timestampUtc'),
      usedSystemOneFastPath: jsonBool(json, 'usedSystemOneFastPath'),
      executionPath:
          jsonStrOrNull(json, 'executionPath') ?? 'system-2-assisted',
      decisionGateMode: jsonStrOrNull(json, 'decisionGateMode') ?? 'Abstain',
      activeVennHeadId: jsonStrOrNull(json, 'activeVennHeadId'),
      selectedRoute: jsonStrOrNull(json, 'selectedRoute') ?? 'none',
      confidence: jsonDouble(json, 'confidence'),
      gateLatencyMs: jsonDouble(json, 'gateLatencyMs'),
      wokenZettelCount: jsonInt(
        json,
        'wokenZettelCount',
        fallback: wokenIds.length,
      ),
      wokenZettelIds: wokenIds,
      storedEntityIds: List<String>.unmodifiable(
        jsonStringList(json, 'storedEntityIds'),
      ),
      estimatedTokensOffloaded: jsonInt(json, 'estimatedTokensOffloaded'),
      activeSkillIds: List<String>.unmodifiable(
        jsonStringList(json, 'activeSkillIds'),
      ),
      outcomeStatus: jsonStrOrNull(json, 'outcomeStatus') ?? 'Pending',
      triggeredRecompile: jsonBool(json, 'triggeredRecompile'),
      autoCompileVersion: jsonInt(json, 'autoCompileVersion'),
    );
  }

  Map<String, dynamic> toJson() => {
    'turnId': turnId,
    if (timestampUtc != null)
      'timestampUtc': timestampUtc!.toUtc().toIso8601String(),
    'usedSystemOneFastPath': usedSystemOneFastPath,
    'executionPath': executionPath,
    'decisionGateMode': decisionGateMode,
    if (activeVennHeadId != null) 'activeVennHeadId': activeVennHeadId,
    'selectedRoute': selectedRoute,
    'confidence': confidence,
    'gateLatencyMs': gateLatencyMs,
    'wokenZettelCount': wokenZettelCount,
    'wokenZettelIds': wokenZettelIds,
    'storedEntityIds': storedEntityIds,
    'estimatedTokensOffloaded': estimatedTokensOffloaded,
    'activeSkillIds': activeSkillIds,
    'outcomeStatus': outcomeStatus,
    'triggeredRecompile': triggeredRecompile,
    'autoCompileVersion': autoCompileVersion,
  };

  final String turnId;
  final DateTime? timestampUtc;
  final bool usedSystemOneFastPath;
  final String executionPath;
  final String decisionGateMode;
  final String? activeVennHeadId;
  final String selectedRoute;
  final double confidence;
  final double gateLatencyMs;
  final int wokenZettelCount;
  final List<String> wokenZettelIds;
  final List<String> storedEntityIds;
  final int estimatedTokensOffloaded;
  final List<String> activeSkillIds;
  final String outcomeStatus;
  final bool triggeredRecompile;
  final int autoCompileVersion;
}

/// Rich embed card attached to a message or feed post (mirrors C# `RichEmbedDto`).
enum RichEmbedKind {
  codePatch,
  skillBundle,
  ciRun,
  casFile,
  pinnedScreen,
  poll;

  static RichEmbedKind parse(Object? raw) {
    if (raw is int) {
      return switch (raw) {
        1 => RichEmbedKind.skillBundle,
        2 => RichEmbedKind.ciRun,
        3 => RichEmbedKind.casFile,
        4 => RichEmbedKind.pinnedScreen,
        5 => RichEmbedKind.poll,
        _ => RichEmbedKind.codePatch,
      };
    }
    return switch ('${raw ?? ''}'.trim().toLowerCase().replaceAll('_', '')) {
      'skillbundle' => RichEmbedKind.skillBundle,
      'cirun' => RichEmbedKind.ciRun,
      'casfile' => RichEmbedKind.casFile,
      'pinnedscreen' => RichEmbedKind.pinnedScreen,
      'poll' => RichEmbedKind.poll,
      _ => RichEmbedKind.codePatch,
    };
  }
}

final class RichEmbedDto {
  const RichEmbedDto({
    required this.kind,
    required this.title,
    this.subtitle,
    this.targetId,
    this.casSha256,
    this.payloadJson,
    this.languageOrMime,
    this.sizeBytes,
  });

  factory RichEmbedDto.fromJson(Map<String, dynamic> json) => RichEmbedDto(
    kind: RichEmbedKind.parse(pickJson(json, 'kind')),
    title: jsonStr(json, 'title'),
    subtitle: jsonStrOrNull(json, 'subtitle'),
    targetId: jsonStrOrNull(json, 'targetId'),
    casSha256: jsonStrOrNull(json, 'casSha256'),
    payloadJson: jsonStrOrNull(json, 'payloadJson'),
    languageOrMime: jsonStrOrNull(json, 'languageOrMime'),
    sizeBytes: jsonIntOrNull(json, 'sizeBytes'),
  );

  final RichEmbedKind kind;
  final String title;
  final String? subtitle;
  final String? targetId;
  final String? casSha256;
  final String? payloadJson;
  final String? languageOrMime;
  final int? sizeBytes;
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
    this.senderAvatarUrl,
    this.isSelf = false,
    this.isIno = false,
    this.createdAt,
    this.editedAt,
    this.deleted = false,
    this.modelId,
    this.modelLabel,
    this.roomOnly = false,
    this.replyToEntryId,
    this.threadRootEntryId,
    this.threadReplyCount = 0,
    this.embeds = const [],
    this.attachments = const [],
    this.reactions = const [],
    this.toolNames = const [],
    this.callSummary,
    this.giReceipt,
    this.errorText,
    this.failed = false,
    this.clientMessageId,
    this.optimistic = false,
  });

  factory ChatEntryDto.fromJson(Map<String, dynamic> json, {String? viewerId}) {
    final role = (jsonStrOrNull(json, 'role') ?? 'assistant').toLowerCase();
    final rawSummary = pickJson(json, 'callSummary');
    final rawGiReceipt = pickJson(json, 'giReceipt');
    final explicitKind = pickJson(json, 'kind');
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

    final senderId =
        jsonStrOrNull(json, 'authorId') ?? jsonStr(json, 'senderId');
    final trimmedViewer = viewerId?.trim() ?? '';
    final explicitSelf = jsonBool(json, 'isSelf');
    final matchesViewer =
        role == 'user' &&
        senderId.isNotEmpty &&
        trimmedViewer.isNotEmpty &&
        senderId.toLowerCase() == trimmedViewer.toLowerCase();
    final isSelf =
        explicitSelf ||
        matchesViewer ||
        (pickJson(json, 'isSelf') == null &&
            pickJson(json, 'IsSelf') == null &&
            role == 'user' &&
            senderId.isEmpty);
    final isIno = jsonBool(json, 'isIno', fallback: role == 'assistant');
    final errorText =
        jsonStrOrNull(json, 'errorText') ?? jsonStrOrNull(json, 'error');

    return ChatEntryDto(
      id: jsonStrOrNull(json, 'entryId') ?? jsonStr(json, 'id'),
      kind: kind,
      role: role,
      text: jsonStrOrNull(json, 'text') ?? jsonStr(json, 'content'),
      senderId: senderId,
      senderName:
          jsonStrOrNull(json, 'authorName') ??
          jsonStrOrNull(json, 'senderName') ??
          (isIno ? 'Ino' : (isSelf ? 'You' : '')),
      senderAvatarUrl:
          jsonStrOrNull(json, 'authorAvatarUrl') ??
          jsonStrOrNull(json, 'senderAvatarUrl'),
      isSelf: isSelf,
      isIno: isIno,
      createdAt:
          jsonDateOrNull(json, 'at') ??
          jsonDateOrNull(json, 'createdAt') ??
          jsonDateOrNull(json, 'timestamp'),
      editedAt: jsonDateOrNull(json, 'editedAt'),
      deleted: jsonBool(json, 'deleted'),
      modelId: jsonStrOrNull(json, 'modelId') ?? jsonStrOrNull(json, 'model'),
      modelLabel: jsonStrOrNull(json, 'modelLabel'),
      roomOnly: jsonBool(json, 'roomOnly'),
      replyToEntryId: jsonStrOrNull(json, 'replyToEntryId'),
      threadRootEntryId: jsonStrOrNull(json, 'threadRootEntryId'),
      threadReplyCount: jsonInt(json, 'threadReplyCount'),
      embeds: List.unmodifiable([
        for (final e in jsonMapList(json, 'embeds')) RichEmbedDto.fromJson(e),
      ]),
      attachments: List.unmodifiable([
        for (final a in jsonMapList(json, 'attachments'))
          ChatAttachmentDto.fromJson(a),
      ]),
      reactions: List.unmodifiable([
        for (final r in jsonMapList(json, 'reactions'))
          ChatReactionDto.fromJson(r),
      ]),
      toolNames: List.unmodifiable(jsonStringList(json, 'toolNames')),
      callSummary: rawSummary is Map
          ? CallSummaryDto.fromJson(Map<String, dynamic>.from(rawSummary))
          : null,
      giReceipt: rawGiReceipt is Map
          ? GiTurnReceiptDto.fromJson(Map<String, dynamic>.from(rawGiReceipt))
          : null,
      errorText: errorText,
      failed: jsonBool(json, 'failed') || errorText != null,
      clientMessageId: jsonStrOrNull(json, 'clientMessageId'),
    );
  }

  final String id;
  final ChatEntryKind kind;
  final String role;
  final String text;
  final String senderId;
  final String senderName;
  final String? senderAvatarUrl;
  final bool isSelf;
  final bool isIno;
  final DateTime? createdAt;
  final DateTime? editedAt;
  final bool deleted;
  final String? modelId;
  final String? modelLabel;
  final bool roomOnly;
  final String? replyToEntryId;
  final String? threadRootEntryId;
  final int threadReplyCount;
  final List<RichEmbedDto> embeds;
  final List<ChatAttachmentDto> attachments;
  final List<ChatReactionDto> reactions;
  final List<String> toolNames;
  final CallSummaryDto? callSummary;
  final GiTurnReceiptDto? giReceipt;
  final String? errorText;
  final bool failed;
  final String? clientMessageId;
  final bool optimistic;
}

/// Live presence snapshot for a thread.
final class ChatPresenceDto {
  const ChatPresenceDto({
    required this.threadId,
    this.members = const [],
    this.onlineCount = 0,
    this.typingNames = const [],
    this.statusText,
  });

  factory ChatPresenceDto.fromMembers(
    String threadId,
    List<ChatPresenceMemberDto> members,
  ) {
    final onlineHumans = members.where((m) => m.isOnline && !m.isAgent).length;
    final onlineAny = members.where((m) => m.isOnline).length;
    return ChatPresenceDto(
      threadId: threadId,
      members: List.unmodifiable(members),
      onlineCount: onlineHumans > 0 ? onlineHumans : onlineAny,
      typingNames: List.unmodifiable([
        for (final m in members)
          if (m.isTyping) m.displayName,
      ]),
    );
  }

  factory ChatPresenceDto.fromJson(
    Map<String, dynamic> json, {
    String fallbackThreadId = '',
  }) {
    final rawMembers = jsonMapList(json, 'members');
    if (rawMembers.isNotEmpty) {
      return ChatPresenceDto.fromMembers(
        jsonStrOrNull(json, 'threadId') ?? fallbackThreadId,
        [for (final m in rawMembers) ChatPresenceMemberDto.fromJson(m)],
      );
    }
    return ChatPresenceDto(
      threadId: jsonStrOrNull(json, 'threadId') ?? fallbackThreadId,
      onlineCount: jsonInt(json, 'onlineCount'),
      typingNames: List.unmodifiable(jsonStringList(json, 'typingNames')),
      statusText: jsonStrOrNull(json, 'statusText'),
    );
  }

  final String threadId;
  final List<ChatPresenceMemberDto> members;
  final int onlineCount;
  final List<String> typingNames;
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
    this.runStatus = ChatRunStatus.idle,
    this.activeModel,
    this.activeModelLabel,
    this.activeProviderIcon,
    this.activeModelAvailable = true,
    this.models = const [],
    this.canCall = true,
    this.canRename = true,
    this.canArchive = true,
    this.canLeave = false,
    this.presence,
  });

  factory ChatThreadPageDto.fromJson(
    Map<String, dynamic> json, {
    String? viewerId,
  }) {
    final rawThread = pickJson(json, 'thread');
    final thread = rawThread is Map
        ? ChatShelfThreadDto.fromJson(Map<String, dynamic>.from(rawThread))
        : ChatShelfThreadDto.fromJson(json);

    final rawMessages = jsonMapList(json, 'messages');
    final rawEntries = rawMessages.isNotEmpty
        ? rawMessages
        : jsonMapList(json, 'entries');

    final hasActiveRun = jsonBool(json, 'hasActiveRun');
    final rawRunStatus = pickJson(json, 'runStatus');
    final runStatus = rawRunStatus != null
        ? ChatRunStatus.parse(rawRunStatus)
        : (hasActiveRun ? ChatRunStatus.running : ChatRunStatus.idle);

    final rawPresence = pickJson(json, 'presence');
    ChatPresenceDto? presence;
    if (rawPresence is List) {
      presence = ChatPresenceDto.fromMembers(thread.threadId, [
        for (final item in rawPresence)
          if (item is Map)
            ChatPresenceMemberDto.fromJson(Map<String, dynamic>.from(item)),
      ]);
    } else if (rawPresence is Map) {
      presence = ChatPresenceDto.fromJson(
        Map<String, dynamic>.from(rawPresence),
        fallbackThreadId: thread.threadId,
      );
    }

    final catalog = _parseModelCatalog(json);
    final activeModelId =
        jsonStrOrNull(json, 'activeModelId') ??
        jsonStrOrNull(json, 'activeModel') ??
        jsonStrOrNull(json, 'model') ??
        catalog.defaultModelId ??
        thread.activeModel;

    return ChatThreadPageDto(
      thread: thread,
      entries: List.unmodifiable([
        for (final e in rawEntries)
          ChatEntryDto.fromJson(e, viewerId: viewerId),
      ]),
      revision: jsonInt(json, 'revision'),
      hasActiveRun: hasActiveRun || runStatus.isBusy,
      activeRunId: jsonStrOrNull(json, 'activeRunId'),
      blocked: jsonBool(json, 'blocked'),
      runStatus: runStatus,
      activeModel: activeModelId,
      activeModelLabel:
          jsonStrOrNull(json, 'activeModelLabel') ?? thread.activeModelLabel,
      activeProviderIcon: jsonStrOrNull(json, 'activeProviderIcon'),
      activeModelAvailable: jsonBool(
        json,
        'activeModelAvailable',
        fallback: true,
      ),
      models: catalog.models,
      canCall: jsonBool(json, 'canCall', fallback: thread.canCall),
      canRename: jsonBool(json, 'canRename', fallback: !thread.isMain),
      canArchive: jsonBool(
        json,
        'canArchive',
        fallback: thread.kind == ChatThreadKind.ino && !thread.isMain,
      ),
      canLeave: jsonBool(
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
  final ChatRunStatus runStatus;
  final String? activeModel;
  final String? activeModelLabel;
  final String? activeProviderIcon;
  final bool activeModelAvailable;
  final List<ModelChoice> models;
  final bool canCall;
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
    List<ModelChoice>? models,
    ChatPresenceDto? presence,
  }) => ChatThreadPageDto(
    thread: thread ?? this.thread,
    entries: entries ?? this.entries,
    revision: revision ?? this.revision,
    hasActiveRun: hasActiveRun ?? this.hasActiveRun,
    activeRunId: activeRunId,
    blocked: blocked,
    runStatus: runStatus ?? this.runStatus,
    activeModel: activeModel ?? this.activeModel,
    activeModelLabel: activeModelLabel ?? this.activeModelLabel,
    activeProviderIcon: activeProviderIcon ?? this.activeProviderIcon,
    activeModelAvailable: activeModelAvailable ?? this.activeModelAvailable,
    models: models ?? this.models,
    canCall: canCall,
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
  Future<void> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  });
  Future<void> stopRun(String threadId);
  Future<void> regenerateReply(String threadId, String replyEntryId);
  Future<ChatShelfThreadDto> createInoSession({String? title, String? model});
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle);
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  });
  Future<void> addMembers(String threadId, List<String> accounts);
  Future<void> removeMember(String threadId, String account);
  Future<void> openThread(String threadId);
  Future<void> renameThread(String threadId, String title);
  Future<void> archiveThread(String threadId);
  Future<void> restoreThread(String threadId);
  Future<int> clearTodaySessions();
  Future<void> setFavourite(String threadId, bool favourite);
  Future<void> setPinned(String threadId, bool pinned);
  Future<void> markRead(String threadId, int revision);
  Future<void> leaveThread(String threadId);
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  });
  Future<void> setTyping(String threadId, bool isTyping);
  Future<void> heartbeatPresence(String threadId);
  Future<void> reactMessage(
    String threadId,
    String entryId,
    String emoji, {
    bool remove = false,
  }) => Future.value();

  Stream<Map<String, dynamic>> watchShelfChanges();
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId);
  Stream<Map<String, dynamic>> watchTextDelta(String threadId);
  Stream<Map<String, dynamic>> watchTyping(String threadId);
}

/// Live [ChatWorkspaceClient] backed by [BrainSessionController] gRPC-Web RPCs and signals.
final class BrainChatWorkspaceClient implements ChatWorkspaceClient {
  BrainChatWorkspaceClient({required this.session});

  static const String neuronContract = ChatWorkspaceRpc.contract;
  static const String neuronKey = ChatWorkspaceRpc.key;
  static const String shelfChangedSignal = 'chat.shelf.changed';

  static const String conversationContract = 'conversation';
  static const String conversationChangedSignal = 'conversation.changed';
  static const String conversationTextDeltaSignal = 'conversation.text-delta';
  static const String conversationTypingSignal = 'conversation.typing';

  /// Formats the conversation grain key (`conversations/$threadId`, or preserves
  /// a cross-brain `{hostBrain}/conversation/conversations/{room}` NeuronId)
  /// for [BrainSessionController.watchSignal].
  static String conversationKey(String threadId) {
    final clean = threadId.trim();
    if (clean.contains('/conversation/conversations/')) {
      return clean;
    }
    return clean.startsWith('conversations/') ? clean : 'conversations/$clean';
  }

  final BrainSessionController session;

  late final ChatWorkspaceRpc _rpc = ChatWorkspaceRpc(session.callNeuron);

  Future<void> _callVoid(Future<Map<String, dynamic>?> call) =>
      call.then((_) {});

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async {
    final raw = await _rpc.getShelf(includeArchived: includeArchived);
    return raw == null
        ? const ChatShelfDto()
        : ChatShelfDto.fromJson(unwrapJsonPayload(raw));
  }

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async {
    final clean = threadId.trim();
    final raw = await _rpc.getThread(clean, sinceRevision: sinceRevision);
    if (raw == null) {
      return ChatThreadPageDto(
        thread: ChatShelfThreadDto(
          threadId: clean,
          kind: ChatThreadKind.ino,
          title: clean == 'main' ? 'Ino' : 'Chat',
          isMain: clean == 'main',
        ),
      );
    }
    return ChatThreadPageDto.fromJson(
      unwrapJsonPayload(raw),
      viewerId:
          session.client?.accountId ??
          session.client?.principalId ??
          session.brainId,
    );
  }

  @override
  Future<void> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  }) => _callVoid(
    _rpc.sendMessage(
      threadId.trim(),
      text,
      model: model,
      attachments: attachments,
      clientMessageId: clientMessageId,
      replyToEntryId: replyToEntryId,
    ),
  );

  @override
  Future<void> stopRun(String threadId) =>
      _callVoid(_rpc.stopRun(threadId.trim()));

  @override
  Future<void> regenerateReply(String threadId, String replyEntryId) =>
      _callVoid(_rpc.regenerateReply(threadId.trim(), replyEntryId.trim()));

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async => ChatShelfThreadDto.fromJson(
    unwrapJsonPayload(await _rpc.createInoSession(title: title, model: model)),
  );

  @override
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle) async =>
      ChatShelfThreadDto.fromJson(
        unwrapJsonPayload(await _rpc.createDm(peerAccountOrHandle.trim())),
      );

  @override
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  }) async => ChatShelfThreadDto.fromJson(
    unwrapJsonPayload(
      await _rpc.createRoom(
        title.trim(),
        memberAccounts,
        includeAssistant: includeIno,
      ),
    ),
  );

  @override
  Future<void> addMembers(String threadId, List<String> accounts) => _callVoid(
    _rpc.addMembers(threadId.trim(), [
      for (final account in accounts) account.trim(),
    ]),
  );

  @override
  Future<void> removeMember(String threadId, String account) =>
      _callVoid(_rpc.removeMember(threadId.trim(), account.trim()));

  @override
  Future<void> openThread(String threadId) =>
      _callVoid(_rpc.openThread(threadId.trim()));

  @override
  Future<void> renameThread(String threadId, String title) =>
      _callVoid(_rpc.renameThread(threadId.trim(), title.trim()));

  @override
  Future<void> archiveThread(String threadId) =>
      _callVoid(_rpc.archiveThread(threadId.trim()));

  @override
  Future<void> restoreThread(String threadId) =>
      _callVoid(_rpc.restoreThread(threadId.trim()));

  @override
  Future<int> clearTodaySessions() async =>
      unwrapJsonInt(await _rpc.clearTodaySessions());

  @override
  Future<void> setFavourite(String threadId, bool favourite) =>
      _callVoid(_rpc.setFavourite(threadId.trim(), favourite));

  @override
  Future<void> setPinned(String threadId, bool pinned) =>
      _callVoid(_rpc.setPinned(threadId.trim(), pinned));

  @override
  Future<void> markRead(String threadId, int revision) =>
      _callVoid(_rpc.markRead(threadId.trim(), revision));

  @override
  Future<void> leaveThread(String threadId) =>
      _callVoid(_rpc.leaveThread(threadId.trim()));

  @override
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  }) => _callVoid(
    _rpc.selectModel(threadId.trim(), model.trim(), makeDefault: makeDefault),
  );

  @override
  Future<void> setTyping(String threadId, bool isTyping) =>
      _callVoid(_rpc.setTyping(threadId.trim(), isTyping));

  @override
  Future<void> heartbeatPresence(String threadId) =>
      _callVoid(_rpc.heartbeatPresence(threadId.trim()));

  @override
  Future<void> reactMessage(
    String threadId,
    String entryId,
    String emoji, {
    bool remove = false,
  }) => _callVoid(
    _rpc.reactMessage(
      threadId.trim(),
      entryId.trim(),
      emoji.trim(),
      remove: remove,
    ),
  );

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() => session.watchSignal(
    ChatWorkspaceRpc.contract,
    ChatWorkspaceRpc.key,
    shelfChangedSignal,
  );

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
