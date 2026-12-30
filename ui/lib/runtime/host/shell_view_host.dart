import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/layout_view_host.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

abstract final class IcShellViewHost {
  static Widget build({
    required UiShellChatNode node,
    required UiNodeBuilder child,
    required void Function(UiCommand command) onDispatch,
  }) => switch (node) {
    HeaderBarUiNode n => IcHeaderBar(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      subtitle: n.subtitle,
      actions: [for (final a in n.actions) child(a)],
    ),
    ChatBubbleUiNode n => IcChatBubble(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      role: n.role,
      text: n.text,
      authorName: n.authorName,
      brandAsset: n.brandAsset,
      modelLabel: n.modelLabel,
      copyText: n.copyText,
      content: [for (final c in n.content) child(c)],
      failed: n.failed,
      sending: n.sending,
      errorText: n.errorText,
      attachments: n.attachments,
      actions: [for (final a in n.actions) child(a)],
      edited: n.edited,
      deleted: n.deleted,
      isEditing: n.isEditing,
      editSaveLabel: n.editSaveLabel,
      onEdit: n.onEdit != null ? () => onDispatch(n.onEdit!) : null,
      onSaveEdit: n.onSaveEdit != null
          ? (value) => onDispatch(n.onSaveEdit!.withValue(value))
          : null,
      onCancelEdit: n.onCancelEdit != null
          ? () => onDispatch(n.onCancelEdit!)
          : null,
      onDelete: n.onDelete != null ? () => onDispatch(n.onDelete!) : null,
    ),
    ActivityCenterUiNode n => _buildActivityCenter(n, onDispatch),
  };

  static Widget _buildActivityCenter(
    ActivityCenterUiNode n,
    void Function(UiCommand command) onDispatch,
  ) {
    final running = [
      for (final r in n.running)
        IcActivityRunningItem(
          kind: '${r['kind'] ?? 'task'}',
          id: '${r['id'] ?? ''}',
          title: '${r['title'] ?? ''}',
          phase: '${r['phase'] ?? 'running'}',
          progress: r['progress'] is num
              ? (r['progress'] as num).toDouble()
              : null,
          detail: r['detail']?.toString(),
          canPause: r['canPause'] == true,
          canResume: r['canResume'] == true,
          canCancel: r['canCancel'] != false,
        ),
    ];
    final notifications = [
      for (final item in n.notifications)
        IcActivityNotificationItem(
          id: '${item['id'] ?? ''}',
          title: '${item['title'] ?? ''}',
          body: '${item['body'] ?? ''}',
          category: '${item['category'] ?? 'info'}',
          read: item['read'] == true,
          actionUrl: item['actionUrl']?.toString(),
        ),
    ];
    final unread = notifications.where((e) => !e.read).length;
    final pill = IcActivityCenterPill(
      runningCount: running.length,
      unreadCount: unread,
      primaryLabel: n.primaryLabel,
      onTap: () {
        if (n.onToggle != null) onDispatch(n.onToggle!);
      },
    );
    if (!n.open) return pill;
    return IcPopover(
      anchor: pill,
      open: true,
      placement: 'below-end',
      framed: false,
      onDismiss: n.onToggle != null ? () => onDispatch(n.onToggle!) : null,
      content: IcActivityCenterPopover(
        running: running,
        notifications: notifications,
        onAction: (kind, id, action) {
          if (n.onAction != null) {
            onDispatch(n.onAction!.withValue('$kind|$id|$action'));
          }
        },
        onMarkRead: n.onMarkRead != null
            ? (id) => onDispatch(n.onMarkRead!.withValue(id))
            : null,
        onMarkAllRead: n.onMarkAllRead != null
            ? () => onDispatch(n.onMarkAllRead!)
            : null,
        onClearNotifications: n.onClearNotifications != null
            ? () => onDispatch(n.onClearNotifications!)
            : null,
        onOpenActionUrl: n.onOpenActionUrl != null
            ? (url) => onDispatch(n.onOpenActionUrl!.withValue(url))
            : null,
        onClose: () {
          if (n.onToggle != null) onDispatch(n.onToggle!);
        },
      ),
    );
  }
}
