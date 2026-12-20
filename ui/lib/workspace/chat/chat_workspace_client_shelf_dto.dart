part of 'chat_workspace_client.dart';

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
