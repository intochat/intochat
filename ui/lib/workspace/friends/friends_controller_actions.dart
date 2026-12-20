part of 'friends_controller.dart';

extension FriendsControllerActions on FriendsController {
  Future<void> searchHandles(String prefix) async {
    if (_disposed) return;
    final clean = prefix.trim();
    if (clean.replaceFirst(RegExp(r'^@+'), '').length < 2) {
      if (_suggestions.isNotEmpty) {
        _suggestions = const [];
        _notify();
      }
      return;
    }
    _searching = true;
    _notify();
    try {
      final found = await client.searchHandles(clean);
      if (_disposed) return;
      _suggestions = found;
    } catch (_) {
      if (!_disposed) _suggestions = const [];
    } finally {
      if (!_disposed) {
        _searching = false;
        _notify();
      }
    }
  }

  Future<ActiveFriendCodeDto?> mintShortCode() async {
    if (_disposed || _mutating) return null;
    _mutating = true;
    _error = null;
    _notice = null;
    _notify();
    try {
      final minted = await client.mintShortCode();
      if (_disposed) return null;
      _now = _clock();
      final merged = <ActiveFriendCodeDto>[
        minted,
        for (final existing in _directory.activeCodes)
          if (existing.code != minted.code) existing,
      ];
      _directory = FriendsDirectoryDto(
        ownHandle: _directory.ownHandle,
        ownDisplayName: _directory.ownDisplayName,
        friends: _directory.friends,
        incomingRequests: _directory.incomingRequests,
        outgoingRequests: _directory.outgoingRequests,
        activeCodes: List.unmodifiable(merged),
      );
      _notice = '15-minute friend code created.';
      _syncCountdownTimer();
      unawaited(refresh(silent: true));
      return minted;
    } catch (err) {
      if (!_disposed) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'generate a friend code',
        );
      }
      return null;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }

  Future<bool> revokeCode(String code) async {
    if (_disposed || _mutating || code.trim().isEmpty) return false;
    _mutating = true;
    _error = null;
    _notice = null;
    _notify();
    try {
      await client.revokeCode(code);
      if (_disposed) return false;
      _directory = FriendsDirectoryDto(
        ownHandle: _directory.ownHandle,
        ownDisplayName: _directory.ownDisplayName,
        friends: _directory.friends,
        incomingRequests: _directory.incomingRequests,
        outgoingRequests: _directory.outgoingRequests,
        activeCodes: List.unmodifiable([
          for (final item in _directory.activeCodes)
            if (item.code != code) item,
        ]),
      );
      _notice = 'Friend code revoked.';
      _syncCountdownTimer();
      unawaited(refresh(silent: true));
      return true;
    } catch (err) {
      if (!_disposed) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'revoke that friend code',
        );
      }
      return false;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }

  Future<FriendEntryDto?> redeemCode(String code) async {
    final trimmed = code.trim();
    if (_disposed || _mutating || trimmed.isEmpty) return null;
    _mutating = true;
    _error = null;
    _notice = null;
    _notify();
    try {
      final friend = await client.redeemCode(trimmed);
      if (_disposed) return null;
      _notice = 'Connected with ${friend.displayName}.';
      await refresh(silent: true);
      return friend;
    } catch (err) {
      if (!_disposed) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'redeem that friend code',
        );
      }
      return null;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }

  Future<FriendHandleLookupDto?> lookupHandle(String handle) async {
    final trimmed = handle.trim();
    if (_disposed || _lookingUp || trimmed.isEmpty) return null;
    _lookingUp = true;
    _lookupError = null;
    _notify();
    try {
      final result = await client.lookupHandle(trimmed);
      if (_disposed) return null;
      _lookupResult = result;
      _suggestions = const [];
      return result;
    } catch (err) {
      if (!_disposed) {
        _lookupResult = null;
        _lookupError = FriendlyErrorFormatter.format(
          err,
          action: 'look up that handle',
        );
      }
      return null;
    } finally {
      if (!_disposed) {
        _lookingUp = false;
        _notify();
      }
    }
  }

  Future<FriendRequestDto?> sendFriendRequest(
    String handle, {
    String? note,
  }) async {
    final trimmed = handle.trim();
    if (_disposed || _mutating || trimmed.isEmpty) return null;
    _mutating = true;
    _error = null;
    _lookupError = null;
    _notice = null;
    _notify();
    try {
      final sent = await client.sendFriendRequest(trimmed, note: note);
      if (_disposed) return null;
      _lookupResult = null;
      final target = sent.toHandle.isNotEmpty ? '@${sent.toHandle}' : trimmed;
      _notice = 'Friend request sent to $target.';
      await refresh(silent: true);
      return sent;
    } catch (err) {
      if (!_disposed) {
        final formatted = FriendlyErrorFormatter.format(
          err,
          action: 'send that friend request',
        );
        _error = formatted;
        _lookupError = formatted;
      }
      return null;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }

  Future<FriendEntryDto?> acceptRequest(String requestId) async {
    if (_disposed || _mutating || requestId.trim().isEmpty) return null;
    _mutating = true;
    _error = null;
    _notice = null;
    _notify();
    try {
      final friend = await client.acceptFriendRequest(requestId);
      if (_disposed) return null;
      _notice = 'Connected with ${friend.displayName}.';
      await refresh(silent: true);
      return friend;
    } catch (err) {
      if (!_disposed) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'accept that friend request',
        );
      }
      return null;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }

  Future<bool> declineRequest(String requestId) async {
    if (_disposed || _mutating || requestId.trim().isEmpty) return false;
    _mutating = true;
    _error = null;
    _notice = null;
    _notify();
    try {
      await client.declineFriendRequest(requestId);
      if (_disposed) return false;
      _notice = 'Friend request declined.';
      await refresh(silent: true);
      return true;
    } catch (err) {
      if (!_disposed) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'decline that friend request',
        );
      }
      return false;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }

  Future<bool> cancelRequest(String requestId) async {
    if (_disposed || _mutating || requestId.trim().isEmpty) return false;
    _mutating = true;
    _error = null;
    _notice = null;
    _notify();
    try {
      await client.cancelFriendRequest(requestId);
      if (_disposed) return false;
      _notice = 'Friend request cancelled.';
      await refresh(silent: true);
      return true;
    } catch (err) {
      if (!_disposed) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'cancel that friend request',
        );
      }
      return false;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }

  Future<bool> unfriend(String account) async {
    if (_disposed || _mutating || account.trim().isEmpty) return false;
    _mutating = true;
    _error = null;
    _notice = null;
    _notify();
    try {
      await client.unfriend(account);
      if (_disposed) return false;
      _notice = 'Removed from friends.';
      await refresh(silent: true);
      return true;
    } catch (err) {
      if (!_disposed) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'remove that friend',
        );
      }
      return false;
    } finally {
      if (!_disposed) {
        _mutating = false;
        _notify();
      }
    }
  }
}
