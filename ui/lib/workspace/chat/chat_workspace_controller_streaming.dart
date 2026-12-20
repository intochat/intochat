part of 'chat_workspace_controller.dart';

extension ChatWorkspaceControllerStreaming on ChatWorkspaceController {
  void notifyComposerChanged(String text) {
    final id = _activeThreadId;
    if (id == null || id.isEmpty || _disposed) return;
    final hasText = text.trim().isNotEmpty;
    if (hasText && !_typingActive) {
      _typingActive = true;
      unawaited(client.setTyping(id, true).catchError((Object _) {}));
    }
    _typingDebounce?.cancel();
    if (!hasText) {
      _clearTypingNow(id);
      return;
    }
    _typingDebounce = Timer(const Duration(seconds: 3), () {
      _clearTypingNow(id);
    });
  }

  void _clearTypingNow(String threadId) {
    _typingDebounce?.cancel();
    _typingDebounce = null;
    if (!_typingActive) return;
    _typingActive = false;
    unawaited(client.setTyping(threadId, false).catchError((Object _) {}));
  }

  void _attachThreadSubscriptions(String threadId) {
    unawaited(_threadChangedSub?.cancel());
    unawaited(_textDeltaSub?.cancel());
    unawaited(_typingSub?.cancel());
    _presenceHeartbeat?.cancel();

    _threadChangedSub = client
        .watchConversationChanged(threadId)
        .listen(
          (_) => unawaited(refreshActiveThread(silent: true)),
          onError: (Object _) {},
        );
    _textDeltaSub = client.watchTextDelta(threadId).listen((payload) {
      if (_disposed || _activeThreadId != threadId) return;
      final done = payload['done'] == true || payload['final'] == true;
      if (done) {
        _awaitingAssistantTurn = false;
        _assistantTurnSafetyTimer?.cancel();
        _assistantTurnSafetyTimer = null;
        _streamingBuffer = '';
        _streamingEntryId = null;
        unawaited(refreshActiveThread(silent: true));
      } else {
        final entryId = (payload['entry'] ?? payload['Entry'])?.toString();
        final delta =
            (payload['delta'] ??
                    payload['Delta'] ??
                    payload['text'] ??
                    payload['chunk'] ??
                    '')
                .toString();
        if (delta.isEmpty) return;

        _awaitingAssistantTurn = false;
        _assistantTurnSafetyTimer?.cancel();
        _assistantTurnSafetyTimer = null;

        if (entryId != null &&
            entryId.isNotEmpty &&
            _streamingEntryId != null &&
            _streamingEntryId != entryId) {
          _streamingBuffer = '';
        }
        if (entryId != null && entryId.isNotEmpty) {
          _streamingEntryId = entryId;
        }

        final rawAt = payload['at'] ?? payload['At'];
        if (rawAt is num) {
          final at = rawAt.toInt();
          if (at == _streamingBuffer.length) {
            _streamingBuffer += delta;
          } else if (at < _streamingBuffer.length) {
            final overlap = _streamingBuffer.length - at;
            if (overlap < delta.length) {
              _streamingBuffer += delta.substring(overlap);
            }
          } else {
            _streamingBuffer += delta;
            unawaited(refreshActiveThread(silent: true));
          }
        } else {
          _streamingBuffer += delta;
        }
      }
      _notify();
    }, onError: (Object _) {});
    _typingSub = client.watchTyping(threadId).listen((payload) {
      if (_disposed || _activeThreadId != threadId) return;
      final rawAccount = payload['account'] ?? payload['Account'];
      if (rawAccount != null && rawAccount.toString().trim().isNotEmpty) {
        final account = rawAccount.toString().trim();
        final isTyping =
            payload['isTyping'] == true || payload['IsTyping'] == true;
        final isAgentAccount =
            account.startsWith('agent:') ||
            account.toLowerCase() == 'ino' ||
            (_activeThread?.presenceMembers.any(
                  (m) => m.account == account && m.isAgent,
                ) ??
                false);
        _typingAccountTimers.remove(account)?.cancel();
        if (isTyping && !isAgentAccount) {
          var label = account;
          for (final member
              in _activeThread?.presenceMembers ??
                  const <ChatPresenceMemberDto>[]) {
            if (member.account == account && member.displayName.isNotEmpty) {
              label = member.displayName;
              break;
            }
          }
          _typingAccountLabels[account] = label;
          _typingAccountTimers[account] = Timer(const Duration(seconds: 6), () {
            _typingAccountTimers.remove(account);
            if (_typingAccountLabels.remove(account) != null) {
              _notify();
            }
          });
        } else {
          _typingAccountLabels.remove(account);
        }
        _notify();
        return;
      }

      final rawNames = payload['typingNames'] ?? payload['names'];
      if (rawNames is List) {
        _liveTypingNames = [
          for (final n in rawNames)
            if (n != null && n.toString().trim().isNotEmpty)
              n.toString().trim(),
        ];
        _notify();
      }
    }, onError: (Object _) {});

    if (enablePresenceHeartbeat) {
      unawaited(client.heartbeatPresence(threadId).catchError((Object _) {}));
      _presenceHeartbeat = Timer.periodic(const Duration(seconds: 30), (_) {
        if (_disposed || _activeThreadId != threadId) return;
        unawaited(client.heartbeatPresence(threadId).catchError((Object _) {}));
      });
    }
  }

  void _clearTypingAccounts() {
    for (final timer in _typingAccountTimers.values) {
      timer.cancel();
    }
    _typingAccountTimers.clear();
    _typingAccountLabels.clear();
  }
}

final class _NoopFriendsClient implements FriendsClient {
  @override
  Future<FriendsDirectoryDto> getDirectory() async =>
      const FriendsDirectoryDto();
  @override
  Future<ActiveFriendCodeDto> mintShortCode() async =>
      const ActiveFriendCodeDto(code: '');
  @override
  Future<void> revokeCode(String code) async {}
  @override
  Future<FriendEntryDto> redeemCode(String code) async =>
      const FriendEntryDto(account: '', handle: '', displayName: '');
  @override
  Future<FriendHandleLookupDto> lookupHandle(String handle) async =>
      FriendHandleLookupDto(handle: handle, found: false);
  @override
  Future<List<FriendHandleLookupDto>> searchHandles(String prefix) async =>
      const [];
  @override
  Future<FriendRequestDto> sendFriendRequest(
    String handle, {
    String? note,
  }) async => const FriendRequestDto(
    requestId: '',
    fromAccount: '',
    fromBrain: '',
    fromHandle: '',
    fromName: '',
    toAccount: '',
    toBrain: '',
    toHandle: '',
  );
  @override
  Future<FriendEntryDto> acceptFriendRequest(String requestId) async =>
      const FriendEntryDto(account: '', handle: '', displayName: '');
  @override
  Future<void> declineFriendRequest(String requestId) async {}
  @override
  Future<void> cancelFriendRequest(String requestId) async {}
  @override
  Future<void> unfriend(String account) async {}
  @override
  Stream<Map<String, dynamic>> watchChanges() => const Stream.empty();
}
