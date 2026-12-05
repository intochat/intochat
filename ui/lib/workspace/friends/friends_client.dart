import 'dart:async';

import '../../src/composition/brain_session_controller.dart';

/// Reads a field from a JSON map accepting either camelCase or PascalCase keys.
Object? _pick(Map<String, dynamic> map, String camel, [String? pascal]) {
  if (map.containsKey(camel)) return map[camel];
  final p =
      pascal ??
      (camel.isEmpty ? camel : camel[0].toUpperCase() + camel.substring(1));
  if (map.containsKey(p)) return map[p];
  return null;
}

/// Extracts a string value, transparently unwrapping `{ "value": "..." }` value objects
/// such as `AccountId`, `BrainId`, and `Code`.
String _str(Map<String, dynamic> map, String camel, [String? pascal]) {
  final v = _pick(map, camel, pascal);
  return _unwrapString(v) ?? '';
}

String? _strOrNull(Map<String, dynamic> map, String camel, [String? pascal]) {
  final s = _unwrapString(_pick(map, camel, pascal));
  return (s == null || s.isEmpty) ? null : s;
}

String? _unwrapString(Object? value) {
  if (value == null) return null;
  if (value is String) return value.trim();
  if (value is Map) {
    final map = Map<String, dynamic>.from(value);
    final inner = _pick(map, 'value') ?? _pick(map, 'id') ?? _pick(map, 'code');
    if (inner != null) return _unwrapString(inner);
  }
  return '$value'.trim();
}

bool _bool(Map<String, dynamic> map, String camel, [String? pascal]) {
  final v = _pick(map, camel, pascal);
  if (v is bool) return v;
  if (v is String) return v.toLowerCase() == 'true';
  return false;
}

DateTime? _dateOrNull(Map<String, dynamic> map, String camel, [String? pascal]) {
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

Map<String, dynamic> _unwrapPayload(Map<String, dynamic>? raw) {
  if (raw == null) return const {};
  final inner = _pick(raw, 'value') ?? _pick(raw, 'result');
  if (inner is Map) return Map<String, dynamic>.from(inner);
  return raw;
}

/// Connected friend entry returned by `IFriends.GetDirectory` / `Redeem` / `AcceptFriendRequest`.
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
  });

  factory FriendEntryDto.fromJson(Map<String, dynamic> json) {
    final account = _str(json, 'account');
    final rawHandle =
        _strOrNull(json, 'handle') ??
        (account.isNotEmpty
            ? account
            : (_strOrNull(json, 'brain') ?? _str(json, 'brainId')));
    final cleanHandle = rawHandle.replaceFirst(RegExp(r'^@+'), '');
    final displayName =
        _strOrNull(json, 'displayName') ??
        _strOrNull(json, 'name') ??
        (cleanHandle.isNotEmpty ? cleanHandle : 'Friend');
    return FriendEntryDto(
      account: account.isNotEmpty ? account : cleanHandle,
      handle: cleanHandle,
      displayName: displayName,
      brainId: _strOrNull(json, 'brain') ?? _str(json, 'brainId'),
      since: _dateOrNull(json, 'since'),
      dmConversationId:
          _strOrNull(json, 'directThreadId') ??
          _strOrNull(json, 'dmConversationId') ??
          _strOrNull(json, 'conversationId') ??
          _strOrNull(json, 'threadId'),
      hasPublicKeys: _bool(json, 'hasPublicKeys'),
      online: _bool(json, 'online'),
      statusLine: _strOrNull(json, 'statusLine'),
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

  String? get directThreadId => dmConversationId;
  String get atHandle => handle.isEmpty ? '' : '@$handle';
}

/// Incoming or outgoing mutual `@handle` friend request.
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
  });

  factory FriendRequestDto.fromJson(Map<String, dynamic> json) {
    final fromHandle = _str(
      json,
      'fromHandle',
    ).replaceFirst(RegExp(r'^@+'), '');
    final toHandle = _str(json, 'toHandle').replaceFirst(RegExp(r'^@+'), '');
    final fromName =
        _strOrNull(json, 'fromName') ??
        (fromHandle.isNotEmpty ? fromHandle : _str(json, 'fromAccount'));
    return FriendRequestDto(
      requestId: _str(json, 'requestId'),
      fromAccount: _str(json, 'fromAccount'),
      fromBrain: _str(json, 'fromBrain'),
      fromHandle: fromHandle,
      fromName: fromName,
      toAccount: _str(json, 'toAccount'),
      toBrain: _str(json, 'toBrain'),
      toHandle: toHandle,
      toName: _strOrNull(json, 'toName'),
      createdAt: _dateOrNull(json, 'createdAt'),
      status: _strOrNull(json, 'status') ?? 'Pending',
      note: _strOrNull(json, 'note'),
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

  bool get isPending => status.toLowerCase() == 'pending' || status == '0';
}

/// Active 15-minute single-use Friend Code.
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
        _strOrNull(json, 'code') ??
        _strOrNull(json, 'shortCode') ??
        _str(json, 'value');
    final expiresAt =
        _dateOrNull(json, 'expiresAt') ??
        _dateOrNull(json, 'expiresAtUtc') ??
        fallbackExpiresAt;
    final hasIsShortCode =
        _pick(json, 'isShortCode') != null;
    return ActiveFriendCodeDto(
      code: code,
      expiresAt: expiresAt,
      isShortCode: hasIsShortCode ? _bool(json, 'isShortCode') : true,
      createdAt:
          _dateOrNull(json, 'createdAt') ?? _dateOrNull(json, 'createdAtUtc'),
    );
  }

  /// Parses either a decoded JSON map (including `{'value': 'ABCD-EFGH-JKMN'}`
  /// produced by [NeuronChannel.call] for plain JSON string responses) or a bare
  /// string code.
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
        _unwrapPayload(Map<String, dynamic>.from(raw)),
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

/// Lookup result for an `@handle` search via `IFriends.LookupHandle`.
final class FriendHandleLookupDto {
  const FriendHandleLookupDto({
    required this.handle,
    required this.found,
    this.brainId,
    this.displayName,
    this.alreadyFriend = false,
    this.hasPendingRequest = false,
  });

  factory FriendHandleLookupDto.fromJson(Map<String, dynamic> json) {
    final handle = _str(json, 'handle').replaceFirst(RegExp(r'^@+'), '');
    return FriendHandleLookupDto(
      handle: handle,
      found: _bool(json, 'found'),
      brainId: _strOrNull(json, 'brain') ?? _strOrNull(json, 'brainId'),
      displayName: _strOrNull(json, 'displayName') ?? _strOrNull(json, 'name'),
      alreadyFriend: _bool(json, 'alreadyFriend'),
      hasPendingRequest: _bool(json, 'hasPendingRequest'),
    );
  }

  final String handle;
  final bool found;
  final String? brainId;
  final String? displayName;
  final bool alreadyFriend;
  final bool hasPendingRequest;

  String get atHandle => handle.isEmpty ? '' : '@$handle';
}

/// Full snapshot returned by `IFriends.GetDirectory`.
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
    final ownHandle = _str(
      json,
      'ownHandle',
    ).replaceFirst(RegExp(r'^@+'), '');
    final ownDisplayName =
        _strOrNull(json, 'ownDisplayName') ??
        (ownHandle.isNotEmpty ? ownHandle : '');
    return FriendsDirectoryDto(
      ownHandle: ownHandle,
      ownDisplayName: ownDisplayName,
      friends: List.unmodifiable([
        for (final item in _mapList(json, 'friends'))
          FriendEntryDto.fromJson(item),
      ]),
      incomingRequests: List.unmodifiable([
        for (final item in _mapList(json, 'incomingRequests'))
          FriendRequestDto.fromJson(item),
      ]),
      outgoingRequests: List.unmodifiable([
        for (final item in _mapList(json, 'outgoingRequests'))
          FriendRequestDto.fromJson(item),
      ]),
      activeCodes: List.unmodifiable([
        for (final item in _mapList(json, 'activeCodes'))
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

/// Typed client contract for the headless `friends` neuron (`IFriends`).
abstract interface class FriendsClient {
  Future<FriendsDirectoryDto> getDirectory();
  Future<ActiveFriendCodeDto> mintShortCode();
  Future<void> revokeCode(String code);
  Future<FriendEntryDto> redeemCode(String code);
  Future<FriendHandleLookupDto> lookupHandle(String handle);
  Future<FriendRequestDto> sendFriendRequest(String handle, {String? note});
  Future<FriendEntryDto> acceptFriendRequest(String requestId);
  Future<void> declineFriendRequest(String requestId);
  Future<void> cancelFriendRequest(String requestId);
  Future<void> unfriend(String account);
  Stream<Map<String, dynamic>> watchChanges();
}

/// Live [FriendsClient] backed by [BrainSessionController] gRPC-Web RPCs and signals.
final class BrainFriendsClient implements FriendsClient {
  BrainFriendsClient({required this.session});

  static const String neuronContract = 'friends';
  static const String neuronKey = 'friends';
  static const String changedSignal = 'friends.changed';

  final BrainSessionController session;

  @override
  Future<FriendsDirectoryDto> getDirectory() async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'GetDirectory',
      const [],
    );
    if (raw == null) return const FriendsDirectoryDto();
    return FriendsDirectoryDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<ActiveFriendCodeDto> mintShortCode() async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'MintShortCode',
      const [],
    );
    final fallbackExpiry = DateTime.now().toUtc().add(
      const Duration(minutes: 15),
    );
    return ActiveFriendCodeDto.fromRaw(
      raw,
      fallbackExpiresAt: fallbackExpiry,
    );
  }

  @override
  Future<void> revokeCode(String code) async {
    await session.callNeuron(neuronContract, neuronKey, 'Revoke', [
      code.trim(),
    ]);
  }

  @override
  Future<FriendEntryDto> redeemCode(String code) async {
    final raw = await session.callNeuron(neuronContract, neuronKey, 'Redeem', [
      code.trim(),
    ]);
    return FriendEntryDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<FriendHandleLookupDto> lookupHandle(String handle) async {
    final clean = handle.trim();
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'LookupHandle',
      [clean],
    );
    if (raw == null) {
      return FriendHandleLookupDto(
        handle: clean.replaceFirst(RegExp(r'^@+'), ''),
        found: false,
      );
    }
    return FriendHandleLookupDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<FriendRequestDto> sendFriendRequest(
    String handle, {
    String? note,
  }) async {
    final cleanNote = note?.trim();
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'SendFriendRequest',
      [handle.trim(), (cleanNote == null || cleanNote.isEmpty) ? null : cleanNote],
    );
    return FriendRequestDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<FriendEntryDto> acceptFriendRequest(String requestId) async {
    final raw = await session.callNeuron(
      neuronContract,
      neuronKey,
      'AcceptFriendRequest',
      [requestId.trim()],
    );
    return FriendEntryDto.fromJson(_unwrapPayload(raw));
  }

  @override
  Future<void> declineFriendRequest(String requestId) async {
    await session.callNeuron(
      neuronContract,
      neuronKey,
      'DeclineFriendRequest',
      [requestId.trim()],
    );
  }

  @override
  Future<void> cancelFriendRequest(String requestId) async {
    await session.callNeuron(
      neuronContract,
      neuronKey,
      'CancelFriendRequest',
      [requestId.trim()],
    );
  }

  @override
  Future<void> unfriend(String account) async {
    await session.callNeuron(neuronContract, neuronKey, 'Unfriend', [
      account.trim(),
    ]);
  }

  @override
  Stream<Map<String, dynamic>> watchChanges() =>
      session.watchSignal(neuronContract, neuronKey, changedSignal);
}
