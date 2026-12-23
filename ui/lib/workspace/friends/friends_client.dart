import 'dart:async';

import '../../src/composition/brain_session_controller.dart';
import '../shared/json_map_reader.dart';

part 'friends_client_dtos.dart';

abstract interface class FriendsClient {
  Future<FriendsDirectoryDto> getDirectory();
  Future<ActiveFriendCodeDto> mintShortCode();
  Future<void> revokeCode(String code);
  Future<FriendEntryDto> redeemCode(String code);
  Future<FriendHandleLookupDto> lookupHandle(String handle);
  Future<List<FriendHandleLookupDto>> searchHandles(String prefix);
  Future<FriendRequestDto> sendFriendRequest(String handle, {String? note});
  Future<FriendEntryDto> acceptFriendRequest(String requestId);
  Future<void> declineFriendRequest(String requestId);
  Future<void> cancelFriendRequest(String requestId);
  Future<void> unfriend(String account);
  Stream<Map<String, dynamic>> watchChanges();
}

final class BrainFriendsClient implements FriendsClient {
  BrainFriendsClient({required this.session});

  static const String neuronContract = 'friends';
  static const String neuronKey = 'friends';
  static const String changedSignal = 'friends.changed';

  final BrainSessionController session;

  Future<Map<String, dynamic>?> _call(
    String method, [
    List<Object?> args = const [],
  ]) => session.callNeuron(neuronContract, neuronKey, method, args);

  Future<void> _callVoid(String method, [List<Object?> args = const []]) =>
      _call(method, args).then((_) {});

  @override
  Future<FriendsDirectoryDto> getDirectory() async {
    final raw = await _call('GetDirectory');
    return raw == null
        ? const FriendsDirectoryDto()
        : FriendsDirectoryDto.fromJson(unwrapJsonPayload(raw));
  }

  @override
  Future<ActiveFriendCodeDto> mintShortCode() async =>
      ActiveFriendCodeDto.fromRaw(
        await _call('MintShortCode'),
        fallbackExpiresAt: DateTime.now().toUtc().add(
          const Duration(minutes: 15),
        ),
      );

  @override
  Future<void> revokeCode(String code) => _callVoid('Revoke', [code.trim()]);

  @override
  Future<FriendEntryDto> redeemCode(String code) async =>
      FriendEntryDto.fromJson(
        unwrapJsonPayload(await _call('Redeem', [code.trim()])),
      );

  @override
  Future<FriendHandleLookupDto> lookupHandle(String handle) async {
    final clean = handle.trim();
    final raw = await _call('LookupHandle', [clean]);
    return raw == null
        ? FriendHandleLookupDto(
            handle: clean.replaceFirst(RegExp(r'^@+'), ''),
            found: false,
          )
        : FriendHandleLookupDto.fromJson(unwrapJsonPayload(raw));
  }

  @override
  Future<List<FriendHandleLookupDto>> searchHandles(String prefix) async {
    final clean = prefix.trim();
    if (clean.length < 2) return const [];
    final raw = await _call('SearchHandles', [clean, 10]);
    if (raw == null) return const [];
    final payload = unwrapJsonPayload(raw);
    return [
      for (final item in jsonMapList(payload, 'results'))
        FriendHandleLookupDto.fromJson(item),
    ];
  }

  @override
  Future<FriendRequestDto> sendFriendRequest(
    String handle, {
    String? note,
  }) async {
    final cleanNote = note?.trim();
    return FriendRequestDto.fromJson(
      unwrapJsonPayload(
        await _call('SendFriendRequest', [
          handle.trim(),
          (cleanNote == null || cleanNote.isEmpty) ? null : cleanNote,
        ]),
      ),
    );
  }

  @override
  Future<FriendEntryDto> acceptFriendRequest(String requestId) async =>
      FriendEntryDto.fromJson(
        unwrapJsonPayload(
          await _call('AcceptFriendRequest', [requestId.trim()]),
        ),
      );

  @override
  Future<void> declineFriendRequest(String requestId) =>
      _callVoid('DeclineFriendRequest', [requestId.trim()]);

  @override
  Future<void> cancelFriendRequest(String requestId) =>
      _callVoid('CancelFriendRequest', [requestId.trim()]);

  @override
  Future<void> unfriend(String account) =>
      _callVoid('Unfriend', [account.trim()]);

  @override
  Stream<Map<String, dynamic>> watchChanges() =>
      session.watchSignal(neuronContract, neuronKey, changedSignal);
}
