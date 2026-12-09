import 'dart:async';

import 'package:flutter/foundation.dart';

import '../../src/core/friendly_error_formatter.dart';
import 'friends_client.dart';

/// Top-level tabs inside [FriendsPanelView].
enum FriendsTab { connected, requests, codes }

/// Native Flutter state controller for the Friends workspace (`DESIGN.md §15.7`).
///
/// Manages the [FriendsDirectoryDto] snapshot, live `friends.changed` signal
/// refreshes, `@handle` lookup state, 1-second active code countdown ticks,
/// and [FriendlyErrorFormatter]-sanitized error banners.
class FriendsController extends ChangeNotifier {
  FriendsController({required this.client, DateTime Function()? clock})
    : _clock = clock ?? (() => DateTime.now().toUtc()) {
    _now = _clock();
  }

  final FriendsClient client;
  final DateTime Function() _clock;

  FriendsDirectoryDto _directory = const FriendsDirectoryDto();
  FriendsTab _tab = FriendsTab.connected;
  bool _initialized = false;
  bool _loading = false;
  bool _mutating = false;
  bool _lookingUp = false;
  bool _disposed = false;

  FriendlyError? _error;
  String? _notice;
  FriendHandleLookupDto? _lookupResult;
  List<FriendHandleLookupDto> _suggestions = const [];
  bool _searching = false;
  FriendlyError? _lookupError;
  late DateTime _now;

  StreamSubscription<Map<String, dynamic>>? _changeSub;
  Timer? _countdownTimer;

  FriendsDirectoryDto get directory => _directory;
  FriendsTab get tab => _tab;
  bool get initialized => _initialized;
  bool get loading => _loading;
  bool get mutating => _mutating;
  bool get lookingUp => _lookingUp;
  FriendlyError? get error => _error;
  String? get notice => _notice;
  FriendHandleLookupDto? get lookupResult => _lookupResult;
  List<FriendHandleLookupDto> get suggestions => _suggestions;
  bool get searching => _searching;
  FriendlyError? get lookupError => _lookupError;
  DateTime get now => _now;

  List<FriendEntryDto> get friends => _directory.friends;
  List<FriendRequestDto> get incomingRequests => _directory.pendingIncoming;
  List<FriendRequestDto> get outgoingRequests => _directory.pendingOutgoing;
  List<ActiveFriendCodeDto> get activeCodes => [
    for (final code in _directory.activeCodes)
      if (!code.isExpiredAt(_now)) code,
  ];

  int get pendingIncomingCount => incomingRequests.length;
  int get totalRequestsCount =>
      incomingRequests.length + outgoingRequests.length;

  /// Formats the remaining lifetime of [code] as tabular `MM:SS` (or `Expired`).
  String formatRemaining(ActiveFriendCodeDto code) {
    final remaining = code.remainingAt(_now);
    if (remaining <= Duration.zero) return 'Expired';
    final minutes = remaining.inMinutes.toString().padLeft(2, '0');
    final seconds = remaining.inSeconds
        .remainder(60)
        .toString()
        .padLeft(2, '0');
    return '$minutes:$seconds';
  }

  void setTab(FriendsTab next) {
    if (_tab == next) return;
    _tab = next;
    _notify();
  }

  void dismissError() {
    if (_error == null) return;
    _error = null;
    _notify();
  }

  void dismissNotice() {
    if (_notice == null) return;
    _notice = null;
    _notify();
  }

  void clearLookup() {
    if (_lookupResult == null && _lookupError == null && _suggestions.isEmpty) {
      return;
    }
    _lookupResult = null;
    _lookupError = null;
    _suggestions = const [];
    _notify();
  }

  /// Type-ahead over public profiles: finding someone should not need the exact spelling.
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

  /// Loads the initial directory and subscribes to live `friends.changed` signals.
  Future<void> initialize() async {
    if (_disposed) return;
    _changeSub ??= client.watchChanges().listen(
      (_) => unawaited(refresh(silent: true)),
      onError: (Object _) {},
    );
    await refresh();
  }

  Future<void> refresh({bool silent = false}) async {
    if (_disposed) return;
    if (!silent) {
      _loading = true;
      _error = null;
      _notify();
    }
    try {
      final dir = await client.getDirectory();
      if (_disposed) return;
      _directory = dir;
      _initialized = true;
      _now = _clock();
      _syncCountdownTimer();
    } catch (err) {
      if (_disposed) return;
      if (!silent) {
        _error = FriendlyErrorFormatter.format(
          err,
          action: 'load your friends',
        );
      }
    } finally {
      if (!_disposed) {
        _loading = false;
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
      // Optimistically show the newly minted code immediately, then reconcile.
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

  void _syncCountdownTimer() {
    final hasLiveCode = _directory.activeCodes.any(
      (code) => code.expiresAt != null && !code.isExpiredAt(_now),
    );
    if (hasLiveCode) {
      _countdownTimer ??= Timer.periodic(const Duration(seconds: 1), (_) {
        if (_disposed) return;
        _now = _clock();
        if (!_directory.activeCodes.any(
          (code) => code.expiresAt != null && !code.isExpiredAt(_now),
        )) {
          _countdownTimer?.cancel();
          _countdownTimer = null;
        }
        _notify();
      });
    } else {
      _countdownTimer?.cancel();
      _countdownTimer = null;
    }
  }

  void _notify() {
    if (!_disposed) notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    _countdownTimer?.cancel();
    _countdownTimer = null;
    unawaited(_changeSub?.cancel());
    _changeSub = null;
    super.dispose();
  }
}
