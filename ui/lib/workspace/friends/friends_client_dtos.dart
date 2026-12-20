part of 'friends_client.dart';

final class FriendEntryDto {
  const FriendEntryDto({
    required this.account,
    required this.handle,
    required this.displayName,
    this.brainId = '',
    this.since,
    this.dmConversationId,
    this.hasPublicKeys = false,
    this.online = false,
    this.statusLine,
    this.avatarUrl,
  });

  factory FriendEntryDto.fromJson(Map<String, dynamic> json) {
    final account = jsonStr(json, 'account');
    final rawHandle =
        jsonStrOrNull(json, 'handle') ??
        (account.isNotEmpty
            ? account
            : (jsonStrOrNull(json, 'brain') ?? jsonStr(json, 'brainId')));
    final cleanHandle = rawHandle.replaceFirst(RegExp(r'^@+'), '');
    final displayName =
        jsonStrOrNull(json, 'displayName') ??
        jsonStrOrNull(json, 'name') ??
        (cleanHandle.isNotEmpty ? cleanHandle : 'Friend');
    return FriendEntryDto(
      account: account.isNotEmpty ? account : cleanHandle,
      handle: cleanHandle,
      displayName: displayName,
      brainId: jsonStrOrNull(json, 'brain') ?? jsonStr(json, 'brainId'),
      since: jsonDateOrNull(json, 'since'),
      dmConversationId:
          jsonStrOrNull(json, 'directThreadId') ??
          jsonStrOrNull(json, 'dmConversationId') ??
          jsonStrOrNull(json, 'conversationId') ??
          jsonStrOrNull(json, 'threadId'),
      hasPublicKeys: jsonBool(json, 'hasPublicKeys'),
      online: jsonBool(json, 'online'),
      statusLine: jsonStrOrNull(json, 'statusLine'),
      avatarUrl: jsonStrOrNull(json, 'avatarUrl'),
    );
  }

  final String account;
  final String handle;
  final String displayName;
  final String brainId;
  final DateTime? since;
  final String? dmConversationId;
  final bool hasPublicKeys;
  final bool online;
  final String? statusLine;
  final String? avatarUrl;

  String? get directThreadId => dmConversationId;
  String get atHandle => handle.isEmpty ? '' : '@$handle';
}

final class FriendRequestDto {
  const FriendRequestDto({
    required this.requestId,
    required this.fromAccount,
    required this.fromBrain,
    required this.fromHandle,
    required this.fromName,
    required this.toAccount,
    required this.toBrain,
    required this.toHandle,
    this.toName,
    this.createdAt,
    this.status = 'Pending',
    this.note,
    this.fromAvatarUrl,
  });

  factory FriendRequestDto.fromJson(Map<String, dynamic> json) {
    final fromHandle = jsonStr(
      json,
      'fromHandle',
    ).replaceFirst(RegExp(r'^@+'), '');
    final toHandle = jsonStr(json, 'toHandle').replaceFirst(RegExp(r'^@+'), '');
    final fromName =
        jsonStrOrNull(json, 'fromName') ??
        (fromHandle.isNotEmpty ? fromHandle : jsonStr(json, 'fromAccount'));
    return FriendRequestDto(
      requestId: jsonStr(json, 'requestId'),
      fromAccount: jsonStr(json, 'fromAccount'),
      fromBrain: jsonStr(json, 'fromBrain'),
      fromHandle: fromHandle,
      fromName: fromName,
      toAccount: jsonStr(json, 'toAccount'),
      toBrain: jsonStr(json, 'toBrain'),
      toHandle: toHandle,
      toName: jsonStrOrNull(json, 'toName'),
      createdAt: jsonDateOrNull(json, 'createdAt'),
      status: jsonStrOrNull(json, 'status') ?? 'Pending',
      note: jsonStrOrNull(json, 'note'),
      fromAvatarUrl: jsonStrOrNull(json, 'fromAvatarUrl'),
    );
  }

  final String requestId;
  final String fromAccount;
  final String fromBrain;
  final String fromHandle;
  final String fromName;
  final String toAccount;
  final String toBrain;
  final String toHandle;
  final String? toName;
  final DateTime? createdAt;
  final String status;
  final String? note;
  final String? fromAvatarUrl;

  bool get isPending => status.toLowerCase() == 'pending' || status == '0';
}

final class ActiveFriendCodeDto {
  const ActiveFriendCodeDto({
    required this.code,
    this.expiresAt,
    this.isShortCode = true,
    this.createdAt,
  });

  factory ActiveFriendCodeDto.fromJson(
    Map<String, dynamic> json, {
    DateTime? fallbackExpiresAt,
  }) {
    final code =
        jsonStrOrNull(json, 'code') ??
        jsonStrOrNull(json, 'shortCode') ??
        jsonStr(json, 'value');
    final expiresAt =
        jsonDateOrNull(json, 'expiresAt') ??
        jsonDateOrNull(json, 'expiresAtUtc') ??
        fallbackExpiresAt;
    final hasIsShortCode = pickJson(json, 'isShortCode') != null;
    return ActiveFriendCodeDto(
      code: code,
      expiresAt: expiresAt,
      isShortCode: hasIsShortCode ? jsonBool(json, 'isShortCode') : true,
      createdAt:
          jsonDateOrNull(json, 'createdAt') ??
          jsonDateOrNull(json, 'createdAtUtc'),
    );
  }

  factory ActiveFriendCodeDto.fromRaw(
    Object? raw, {
    DateTime? fallbackExpiresAt,
  }) {
    if (raw is String) {
      return ActiveFriendCodeDto(
        code: raw.trim(),
        expiresAt: fallbackExpiresAt,
      );
    }
    if (raw is Map) {
      return ActiveFriendCodeDto.fromJson(
        unwrapJsonPayload(Map<String, dynamic>.from(raw)),
        fallbackExpiresAt: fallbackExpiresAt,
      );
    }
    return ActiveFriendCodeDto(code: '', expiresAt: fallbackExpiresAt);
  }

  final String code;
  final DateTime? expiresAt;
  final bool isShortCode;
  final DateTime? createdAt;

  Duration remainingAt(DateTime nowUtc) {
    final exp = expiresAt;
    if (exp == null) return Duration.zero;
    final diff = exp.difference(nowUtc.toUtc());
    return diff.isNegative ? Duration.zero : diff;
  }

  bool isExpiredAt(DateTime nowUtc) =>
      expiresAt != null && !expiresAt!.isAfter(nowUtc.toUtc());
}

final class FriendHandleLookupDto {
  const FriendHandleLookupDto({
    required this.handle,
    required this.found,
    this.brainId,
    this.displayName,
    this.alreadyFriend = false,
    this.hasPendingRequest = false,
    this.avatarUrl,
  });

  factory FriendHandleLookupDto.fromJson(Map<String, dynamic> json) {
    final handle = jsonStr(json, 'handle').replaceFirst(RegExp(r'^@+'), '');
    return FriendHandleLookupDto(
      handle: handle,
      found: jsonBool(json, 'found'),
      brainId: jsonStrOrNull(json, 'brain') ?? jsonStrOrNull(json, 'brainId'),
      displayName:
          jsonStrOrNull(json, 'displayName') ?? jsonStrOrNull(json, 'name'),
      alreadyFriend: jsonBool(json, 'alreadyFriend'),
      hasPendingRequest: jsonBool(json, 'hasPendingRequest'),
      avatarUrl: jsonStrOrNull(json, 'avatarUrl'),
    );
  }

  final String handle;
  final bool found;
  final String? brainId;
  final String? displayName;
  final bool alreadyFriend;
  final bool hasPendingRequest;
  final String? avatarUrl;

  String get atHandle => handle.isEmpty ? '' : '@$handle';
}

final class FriendsDirectoryDto {
  const FriendsDirectoryDto({
    this.ownHandle = '',
    this.ownDisplayName = '',
    this.friends = const [],
    this.incomingRequests = const [],
    this.outgoingRequests = const [],
    this.activeCodes = const [],
  });

  factory FriendsDirectoryDto.fromJson(Map<String, dynamic> json) {
    final ownHandle = jsonStr(
      json,
      'ownHandle',
    ).replaceFirst(RegExp(r'^@+'), '');
    final ownDisplayName =
        jsonStrOrNull(json, 'ownDisplayName') ??
        (ownHandle.isNotEmpty ? ownHandle : '');
    return FriendsDirectoryDto(
      ownHandle: ownHandle,
      ownDisplayName: ownDisplayName,
      friends: List.unmodifiable([
        for (final item in jsonMapList(json, 'friends'))
          FriendEntryDto.fromJson(item),
      ]),
      incomingRequests: List.unmodifiable([
        for (final item in jsonMapList(json, 'incomingRequests'))
          FriendRequestDto.fromJson(item),
      ]),
      outgoingRequests: List.unmodifiable([
        for (final item in jsonMapList(json, 'outgoingRequests'))
          FriendRequestDto.fromJson(item),
      ]),
      activeCodes: List.unmodifiable([
        for (final item in jsonMapList(json, 'activeCodes'))
          ActiveFriendCodeDto.fromJson(item),
      ]),
    );
  }

  final String ownHandle;
  final String ownDisplayName;
  final List<FriendEntryDto> friends;
  final List<FriendRequestDto> incomingRequests;
  final List<FriendRequestDto> outgoingRequests;
  final List<ActiveFriendCodeDto> activeCodes;

  List<FriendRequestDto> get pendingIncoming => [
    for (final req in incomingRequests)
      if (req.isPending) req,
  ];

  List<FriendRequestDto> get pendingOutgoing => [
    for (final req in outgoingRequests)
      if (req.isPending) req,
  ];

  int get pendingRequestCount => pendingIncoming.length;
}
