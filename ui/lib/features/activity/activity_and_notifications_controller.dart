import 'dart:async';

import 'package:flutter/foundation.dart';

import 'package:intochat_os_flutter_shell/controls/overlays/ic_activity_center.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_transfer_activity_pill.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

@immutable
final class MilestoneToastItem {
  const MilestoneToastItem({
    required this.id,
    required this.title,
    required this.body,
  });

  final String id;
  final String title;
  final String body;
}

final class ActivityAndNotificationsController extends ChangeNotifier {
  ActivityAndNotificationsController(this._client);

  final KernelClient? _client;
  Timer? _timer;
  List<IcActivityRunningItem> _running = const [];
  List<TransferActivityItem> _transfers = const [];
  List<IcActivityNotificationItem> _notifications = const [];
  int _unreadCount = 0;
  String _assistantName = 'Ino';
  MilestoneToastItem? _activeToast;
  final Set<String> _seenNotificationIds = <String>{};
  bool _bridgeOptedIn = false;
  bool _hydrationDismissed = false;
  bool _disposed = false;

  List<IcActivityRunningItem> get running => _running;
  List<TransferActivityItem> get transfers => _transfers;
  List<IcActivityNotificationItem> get notifications => _notifications;
  int get unreadCount => _unreadCount;
  String get assistantName => _assistantName;
  MilestoneToastItem? get activeToast => _activeToast;
  bool get bridgeOptedIn => _bridgeOptedIn;
  bool get hydrationDismissed => _hydrationDismissed;

  TransferActivityItem? get primaryActiveTransfer {
    for (final item in _transfers) {
      if (item.isActive) return item;
    }
    return null;
  }

  String? get primaryRunningLabel {
    if (_running.isEmpty) return null;
    final first = _running.first;
    if (first.progress != null) {
      return '${first.title} · ${(first.progress! * 100).round()}%';
    }
    return _running.length == 1 ? first.title : '${_running.length} running';
  }

  void start() {
    if (_client == null || _timer != null) return;
    unawaited(refresh());
    _timer = Timer.periodic(
      const Duration(seconds: 2),
      (_) => unawaited(refresh()),
    );
  }

  Future<void> refresh() async {
    final client = _client;
    if (client == null || _disposed) return;
    try {
      final snapshot = await client.fetchActivitySnapshot();
      if (snapshot != null) {
        final rawRunning = snapshot['running'];
        final nextRunning = <IcActivityRunningItem>[];
        if (rawRunning is List) {
          for (final item in rawRunning) {
            if (item is Map) {
              final kind = (item['kind'] ?? 'transfer').toString();
              final phase = (item['phase'] ?? 'Running').toString();
              nextRunning.add(
                IcActivityRunningItem(
                  kind: kind,
                  id: (item['id'] ?? '').toString(),
                  title: (item['title'] ?? '').toString(),
                  phase: phase,
                  progress: item['progress'] is num
                      ? (item['progress'] as num).toDouble().clamp(0.0, 1.0)
                      : null,
                  detail: item['detail']?.toString(),
                  canPause:
                      item['canPause'] == true ||
                      (kind == 'transfer' &&
                          phase.toLowerCase() == 'downloading'),
                  canResume:
                      item['canResume'] == true ||
                      (kind == 'transfer' && phase.toLowerCase() == 'paused'),
                  canCancel: item['canCancel'] != false,
                ),
              );
            }
          }
        }
        _running = nextRunning;

        final rawNotes = snapshot['notifications'];
        if (rawNotes is List) {
          _notifications = [
            for (final n in rawNotes)
              if (n is Map)
                IcActivityNotificationItem(
                  id: (n['id'] ?? '').toString(),
                  title: (n['title'] ?? 'Notification').toString(),
                  body: (n['body'] ?? '').toString(),
                  category: (n['category'] ?? 'general').toString(),
                  read: n['read'] == true || n['isRead'] == true,
                  actionUrl: n['actionUrl']?.toString(),
                ),
          ];
        }
        _unreadCount = snapshot['unreadCount'] is num
            ? (snapshot['unreadCount'] as num).toInt()
            : _notifications.where((n) => !n.read).length;
        final rawName = snapshot['assistantName']?.toString().trim();
        if (rawName != null && rawName.isNotEmpty) {
          _assistantName = rawName;
        }
      } else {
        final raw = await client.listModelTransfers();
        final nextTransfers = [
          for (final m in raw)
            TransferActivityItem(
              modelId: (m['modelId'] ?? '').toString(),
              displayName: (m['modelId'] ?? '').toString(),
              phase: (m['phase'] ?? 'Queued').toString(),
              bytesReceived: (m['bytesReceived'] is num)
                  ? (m['bytesReceived'] as num).toInt()
                  : 0,
              totalBytes: (m['totalBytes'] is num)
                  ? (m['totalBytes'] as num).toInt()
                  : 0,
              speedBytesPerSec: (m['speedBytesPerSec'] is num)
                  ? (m['speedBytesPerSec'] as num).toInt()
                  : 0,
              etaSeconds: (m['etaSeconds'] is num)
                  ? (m['etaSeconds'] as num).toInt()
                  : null,
              error: m['error']?.toString(),
            ),
        ];
        _transfers = nextTransfers;
        _running = [
          for (final t in nextTransfers)
            if (t.isActive || t.phase.toLowerCase() == 'paused')
              IcActivityRunningItem(
                kind: 'transfer',
                id: t.modelId,
                title: 'Downloading ${t.displayName}',
                phase: t.phase,
                progress: t.totalBytes > 0
                    ? (t.bytesReceived / t.totalBytes).clamp(0.0, 1.0)
                    : null,
                canPause: t.phase.toLowerCase() == 'downloading',
                canResume: t.phase.toLowerCase() == 'paused',
                canCancel: true,
              ),
        ];

        final notes = await client.listUnreadAiNotifications();
        _notifications = [
          for (final n in notes)
            IcActivityNotificationItem(
              id: (n['id'] ?? '').toString(),
              title: (n['title'] ?? 'Notification').toString(),
              body: (n['body'] ?? '').toString(),
              category: (n['category'] ?? 'ai.models').toString(),
              read: n['isRead'] == true,
              actionUrl: n['actionUrl']?.toString(),
            ),
        ];
        _unreadCount = _notifications.where((n) => !n.read).length;
      }

      for (final n in _notifications) {
        if (!n.read && n.id.isNotEmpty && _seenNotificationIds.add(n.id)) {
          _activeToast = MilestoneToastItem(
            id: n.id,
            title: n.title,
            body: n.body,
          );
          break;
        }
      }
      if (!_disposed) notifyListeners();
    } catch (_) {}
  }

  Future<void> triggerAction(String kind, String id, String action) async {
    if (kind == 'transfer') {
      await _client?.postProvisionerAction(action, modelId: id);
    } else if (kind == 'orchestration' && action == 'cancel') {
      await _client?.postOrchestrationCancel(id);
    }
    await refresh();
  }

  Future<void> markRead(String id) async {
    await _client?.markNotificationRead(id);
    await refresh();
  }

  Future<void> markAllRead() async {
    await _client?.markAllNotificationsRead();
    await refresh();
  }

  Future<void> pause(String modelId) =>
      triggerAction('transfer', modelId, 'pause');

  Future<void> resume(String modelId) =>
      triggerAction('transfer', modelId, 'resume');

  Future<void> cancel(String modelId) =>
      triggerAction('transfer', modelId, 'cancel');

  Future<void> optInInstantBridge() async {
    _bridgeOptedIn = true;
    notifyListeners();
    await _client?.postProvisionerAction('bridge-opt-in');
  }

  Future<void> notifyThinkingToggled() async {
    await _client?.postProvisionerAction('thinking-toggled');
  }

  void dismissHydrationBanner() {
    _hydrationDismissed = true;
    notifyListeners();
  }

  void dismissToast() {
    final id = _activeToast?.id;
    _activeToast = null;
    notifyListeners();
    if (id != null && id.isNotEmpty) {
      unawaited(_client?.markNotificationRead(id));
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _timer?.cancel();
    super.dispose();
  }
}
