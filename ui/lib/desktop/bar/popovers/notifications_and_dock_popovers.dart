part of '../desktop_overlays.dart';

String? _extractAppId(String sourceApp) {
  final idx = sourceApp.indexOf('/apps/');
  if (idx >= 0) {
    final rest = sourceApp.substring(idx + 6);
    if (rest.isNotEmpty) return rest;
  }
  return switch (sourceApp) {
    'os' || 'user' || 'scheduler' || '' => null,
    'assistant' => 'ino',
    _ => sourceApp,
  };
}

class _NotificationsPopover extends StatelessWidget {
  const _NotificationsPopover({
    required this.notificationsCount,
    required this.notifications,
    required this.loaded,
    required this.loading,
    required this.onTapNotification,
    required this.onOpenSettings,
    required this.onMarkAllRead,
    this.onClearAll,
  });

  final int notificationsCount;
  final List<OsNotificationItem> notifications;
  final bool loaded;
  final bool loading;
  final ValueChanged<OsNotificationItem> onTapNotification;
  final VoidCallback onOpenSettings;
  final VoidCallback onMarkAllRead;
  final VoidCallback? onClearAll;

  static String _formatAge(DateTime createdUtc) {
    final diff = DateTime.now().toUtc().difference(createdUtc.toUtc());
    if (diff.inSeconds < 60) return 'now';
    if (diff.inMinutes < 60) return '${diff.inMinutes}m';
    if (diff.inHours < 24) return '${diff.inHours}h';
    return '${diff.inDays}d';
  }

  static (IconData, Color) _priorityIcon(
    OsNotificationPriority priority,
    UiColors c,
  ) => switch (priority) {
    OsNotificationPriority.urgent => (LucideIcons.triangleAlert, c.error),
    OsNotificationPriority.high => (LucideIcons.hand, c.working),
    OsNotificationPriority.low => (LucideIcons.bell, c.textMuted),
    OsNotificationPriority.normal => (LucideIcons.sparkles, c.accent),
  };

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final hasUnread =
        notificationsCount > 0 || notifications.any((n) => !n.read);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        _buildHeader(
          c,
          hasUnread: hasUnread,
          hasItems: loaded && notifications.isNotEmpty,
        ),
        if (loading && notifications.isEmpty)
          Padding(
            key: const ValueKey('popover-notifications-loading'),
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 18),
            child: Center(
              child: Text(
                'Loading notifications…',
                style: UiType.textStyle(12.5, color: c.textMuted),
              ),
            ),
          )
        else if (!loaded || notifications.isEmpty)
          Padding(
            key: const ValueKey('popover-notifications-empty'),
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 20),
            child: Center(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(LucideIcons.bellOff, size: 20, color: c.textSubtle),
                  const SizedBox(height: 6),
                  Text(
                    'No notifications yet',
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ],
              ),
            ),
          )
        else
          ConstrainedBox(
            constraints: const BoxConstraints(maxHeight: 300),
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  for (final it in notifications)
                    _PopoverRow(
                      key: ValueKey('popover-notification-${it.id}'),
                      onTap: () => onTapNotification(it),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(vertical: 4),
                        child: Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Padding(
                              padding: const EdgeInsets.only(top: 2),
                              child: Icon(
                                _priorityIcon(it.priority, c).$1,
                                size: 15,
                                color: _priorityIcon(it.priority, c).$2,
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    it.title,
                                    style: UiType.textStyle(
                                      13,
                                      weight: it.read
                                          ? FontWeight.w500
                                          : FontWeight.w600,
                                      color: it.read
                                          ? c.textBody
                                          : c.textStrong,
                                    ),
                                  ),
                                  if (it.body.isNotEmpty) ...[
                                    const SizedBox(height: 1),
                                    Text(
                                      it.body,
                                      style: UiType.textStyle(
                                        12,
                                        color: c.textMuted,
                                      ),
                                    ),
                                  ],
                                ],
                              ),
                            ),
                            const SizedBox(width: 8),
                            Column(
                              crossAxisAlignment: CrossAxisAlignment.end,
                              children: [
                                Text(
                                  _formatAge(it.createdUtc),
                                  style: UiType.textStyle(
                                    11.5,
                                    color: c.textSubtle,
                                    tnum: true,
                                  ),
                                ),
                                if (!it.read) ...[
                                  const SizedBox(height: 4),
                                  Container(
                                    width: 6,
                                    height: 6,
                                    decoration: BoxDecoration(
                                      color: c.accent,
                                      shape: BoxShape.circle,
                                    ),
                                  ),
                                ],
                              ],
                            ),
                          ],
                        ),
                      ),
                    ),
                ],
              ),
            ),
          ),
        const _PopoverDivider(),
        _PopoverItem(
          key: const ValueKey('popover-notifications-settings'),
          icon: LucideIcons.bell,
          label: 'Notification settings',
          onTap: onOpenSettings,
        ),
      ],
    );
  }

  Widget _buildHeader(
    UiColors c, {
    required bool hasUnread,
    required bool hasItems,
  }) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(8, 4, 8, 6),
      child: Row(
        children: [
          Expanded(
            child: Text(
              'Notifications',
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.textMuted,
              ),
            ),
          ),
          if (hasUnread)
            GestureDetector(
              key: const ValueKey('popover-notifications-mark-read'),
              onTap: onMarkAllRead,
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: Text(
                  'Mark all as read',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: c.accent,
                  ),
                ),
              ),
            ),
          if (hasItems && onClearAll != null) ...[
            if (hasUnread) const SizedBox(width: 10),
            GestureDetector(
              key: const ValueKey('popover-notifications-clear'),
              onTap: onClearAll,
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: Text(
                  'Clear all',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: c.textMuted,
                  ),
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

