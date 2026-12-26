part of 'chat_workspace_client.dart';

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
          if (m.isTyping && !m.isAgent) m.displayName,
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

    final activeRunId = jsonStrOrNull(json, 'activeRunId');
    final hasActiveRun =
        jsonBool(json, 'hasActiveRun') ||
        (activeRunId != null && activeRunId.isNotEmpty);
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
