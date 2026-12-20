part of 'brain_session_controller.dart';

extension BrainSessionInboxExtension on BrainSessionController {
  void _subscribeNotifications(int epoch) {
    _notificationsSub?.cancel();
    _notificationsSub = null;
    if (_watchSignalOverride == null &&
        (_client == null || !_client.grpcLive)) {
      return;
    }
    try {
      _notificationsSub =
          watchSignal(
            BrainSessionController._notificationsContract,
            'inbox',
            'NotificationSent',
          ).listen((_) {
            if (!_disposed && epoch == _epoch) {
              unawaited(loadNotifications());
            }
          }, onError: (Object _) {});
    } catch (_) {}
  }

  Future<void> loadCompute({bool notifyStart = true}) async {
    final client = _client;
    if (client == null || _disposed) return;
    final epoch = _epoch;
    final brain = _brainId;
    if (!_computeLoaded) {
      _computeLoading = true;
      if (notifyStart) _notify();
    }
    try {
      final now = DateTime.now();
      final dayStart = DateTime(now.year, now.month, now.day);
      final summary = await client.readCompute(
        brain,
        by: 'app',
        since: dayStart,
      );
      if (_disposed || epoch != _epoch) return;
      _computeSummary = summary;
      _computeLoaded = true;
      _computeLoading = false;
      _notify();
    } catch (_) {
      if (_disposed || epoch != _epoch) return;
      _computeLoading = false;
      _notify();
    }
  }

  Future<void> loadNotifications({bool notifyStart = true}) async {
    final client = _client;
    if (client == null || _disposed) return;
    final epoch = _epoch;
    final brain = _brainId;
    if (!_notificationsLoaded) {
      _notificationsLoading = true;
      if (notifyStart) _notify();
    }
    try {
      final result = await client.listNotifications(brain);
      if (_disposed || epoch != _epoch) return;
      _notifications = result.items;
      _unreadNotifications = result.unreadCount;
      _notificationsLoaded = true;
      _notificationsLoading = false;
      _notify();
    } catch (_) {
      if (_disposed || epoch != _epoch) return;
      _notificationsLoading = false;
      _notify();
    }
  }

  void markNotificationRead(String id) {
    var decremented = false;
    _notifications = [
      for (final item in _notifications)
        if (item.id == id && !item.read)
          (() {
            decremented = true;
            return item.copyWith(read: true);
          })()
        else
          item,
    ];
    if (decremented && _unreadNotifications > 0) {
      _unreadNotifications--;
    }
    _notify();
    final client = _client;
    if (client == null) return;
    final epoch = _epoch;
    unawaited(
      client
          .markNotificationRead(_brainId, id)
          .then((_) {
            if (!_disposed && epoch == _epoch) return loadNotifications();
          })
          .catchError((Object _) {}),
    );
  }

  void markAllNotificationsRead() {
    _notifications = [
      for (final item in _notifications)
        item.read ? item : item.copyWith(read: true),
    ];
    _unreadNotifications = 0;
    _notify();
    final client = _client;
    if (client == null) return;
    final epoch = _epoch;
    unawaited(
      client
          .markAllNotificationsRead(_brainId)
          .then((_) {
            if (!_disposed && epoch == _epoch) return loadNotifications();
          })
          .catchError((Object _) {}),
    );
  }

  void clearNotifications() {
    _notifications = const [];
    _unreadNotifications = 0;
    _notify();
    final client = _client;
    if (client == null) return;
    final epoch = _epoch;
    unawaited(
      client
          .clearNotifications(_brainId)
          .then((_) {
            if (!_disposed && epoch == _epoch) return loadNotifications();
          })
          .catchError((Object _) {}),
    );
  }
}
