import '../../generated/wire_models.dart';


extension BrainEntryKind on BrainEntry {
  bool get isCircle => kind == BrainKind.circle;
}

extension ComputeCostAttempt on ComputeCost {
  bool get isPending => const {
    ExternalCallState.reserved,
    ExternalCallState.dispatchStarted,
    ExternalCallState.outcomeKnown,
    ExternalCallState.uncertain,
  }.contains(attemptState);
}

extension DesktopWindowNumbering on DesktopWindowProjection {
  int get numericId {
    final digits = RegExp(r'(\d+)$').firstMatch(id)?.group(1);
    return digits != null ? int.parse(digits) : id.hashCode.abs() % 999 + 1;
  }

  int get activeTabIndex {
    final idx = tabs.indexWhere((t) => t.id == activeTabId || t.selected);
    return idx >= 0 ? idx : 0;
  }
}

extension OsNotificationItemCopy on OsNotificationItem {
  OsNotificationItem copyWith({bool? read, DateTime? readUtc}) =>
      OsNotificationItem(
        id: id,
        brainId: brainId,
        sourceApp: sourceApp,
        title: title,
        body: body,
        priority: priority,
        category: category,
        actionUrl: actionUrl,
        read: read ?? this.read,
        createdUtc: createdUtc,
        readUtc: readUtc ?? this.readUtc,
      );
}
