import 'dart:async';

import 'package:flutter/foundation.dart';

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

/// Polls active model transfers & deduplicated `ai.models` notifications from
/// `IntoChat.Kernel` when connected, powering `IcTransferActivityPill`,
/// `IcHydrationBanner`, and top-right milestone toasts.
final class TransferActivityController extends ChangeNotifier {
  TransferActivityController(this._client);

  final KernelClient? _client;
  Timer? _timer;
  List<TransferActivityItem> _transfers = const [];
  MilestoneToastItem? _activeToast;
  final Set<String> _seenNotificationIds = <String>{};
  bool _bridgeOptedIn = false;
  bool _hydrationDismissed = false;
  bool _disposed = false;

  List<TransferActivityItem> get transfers => _transfers;
  MilestoneToastItem? get activeToast => _activeToast;
  bool get bridgeOptedIn => _bridgeOptedIn;
  bool get hydrationDismissed => _hydrationDismissed;

  TransferActivityItem? get primaryActiveTransfer {
    for (final item in _transfers) {
      if (item.isActive) return item;
    }
    return null;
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
      final raw = await client.listModelTransfers();
      final next = [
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
      _transfers = next;

      final notes = await client.listUnreadAiNotifications();
      for (final n in notes) {
        final id = (n['id'] ?? '').toString();
        if (id.isNotEmpty && _seenNotificationIds.add(id)) {
          _activeToast = MilestoneToastItem(
            id: id,
            title: (n['title'] ?? 'Model Update').toString(),
            body: (n['body'] ?? '').toString(),
          );
          break;
        }
      }
      if (!_disposed) notifyListeners();
    } catch (_) {}
  }

  Future<void> pause(String modelId) async {
    await _client?.postProvisionerAction('pause', modelId: modelId);
    await refresh();
  }

  Future<void> resume(String modelId) async {
    await _client?.postProvisionerAction('resume', modelId: modelId);
    await refresh();
  }

  Future<void> cancel(String modelId) async {
    await _client?.postProvisionerAction('cancel', modelId: modelId);
    await refresh();
  }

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
