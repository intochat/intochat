import 'dart:async';

import 'package:flutter/foundation.dart';

import '../../src/core/friendly_error_formatter.dart';
import 'friends_client.dart';

part 'friends_controller_actions.dart';

enum FriendsTab { connected, requests, codes }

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
