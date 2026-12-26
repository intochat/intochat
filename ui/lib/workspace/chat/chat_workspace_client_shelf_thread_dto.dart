part of 'chat_workspace_client.dart';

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
          jsonStrOrNull(json, 'lastPreview') ??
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
  final String? activeCallHostBrainId;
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
