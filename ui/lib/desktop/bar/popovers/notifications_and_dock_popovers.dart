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

class _DockContextMenu extends StatelessWidget {
  const _DockContextMenu({
    required this.appId,
    this.appTitle,
    required this.isPinned,
    required this.appWindows,
    required this.onFocusWindow,
    required this.onNewWindow,
    required this.onTogglePin,
    required this.onOpenSettings,
    required this.onQuit,
  });

  final String appId;
  final String? appTitle;
  final bool isPinned;
  final List<DesktopWindowSummary> appWindows;
  final ValueChanged<String> onFocusWindow;
  final VoidCallback onNewWindow;
  final VoidCallback onTogglePin;
  final VoidCallback onOpenSettings;
  final VoidCallback onQuit;

  String get _appName {
    final custom = appTitle?.trim();
    if (custom != null && custom.isNotEmpty) return custom;
    return IcAppIcon.humanizeAppTitle(appId);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(8, 4, 8, 6),
          child: Row(
            children: [
              IcAppIcon(appId: appId, size: 18),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  _appName,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w700,
                    color: c.textStrong,
                  ),
                ),
              ),
            ],
          ),
        ),
        if (appWindows.isNotEmpty) ...[
          for (final w in appWindows)
            _PopoverItem(
              icon: LucideIcons.appWindow,
              label: w.title,
              onTap: () => onFocusWindow(w.windowId),
            ),
          const _PopoverDivider(),
        ],
        _PopoverItem(
          key: const ValueKey('dock-menu-new-window'),
          icon: LucideIcons.plus,
          label: 'New window',
          onTap: onNewWindow,
        ),
        _PopoverItem(
          key: const ValueKey('dock-menu-pin'),
          icon: isPinned ? LucideIcons.pinOff : LucideIcons.pin,
          label: isPinned ? 'Unpin from Dock' : 'Pin to Dock',
          onTap: onTogglePin,
        ),
        _PopoverItem(
          key: const ValueKey('dock-menu-settings'),
          icon: LucideIcons.slidersHorizontal,
          label: 'App settings…',
          onTap: onOpenSettings,
        ),
        if (appWindows.isNotEmpty) ...[
          const _PopoverDivider(),
          _PopoverItem(
            key: const ValueKey('dock-menu-quit'),
            icon: LucideIcons.x,
            label: 'Quit $_appName',
            danger: true,
            onTap: onQuit,
          ),
        ],
      ],
    );
  }
}

class _PopoverDivider extends StatelessWidget {
  const _PopoverDivider();

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      height: 1,
      margin: const EdgeInsets.symmetric(vertical: 6),
      color: c.borderHairline,
    );
  }
}

class _PopoverItem extends StatefulWidget {
  const _PopoverItem({
    super.key,
    required this.icon,
    required this.label,
    required this.onTap,
    this.trailing,
    this.danger = false,
  });

  final IconData icon;
  final String label;
  final VoidCallback onTap;
  final String? trailing;
  final bool danger;

  @override
  State<_PopoverItem> createState() => _PopoverItemState();
}

class _PopoverItemState extends State<_PopoverItem> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final hoverBg = widget.danger ? c.error : c.hoverOverlay;
    final fg = widget.danger ? (_hover ? c.onAccent : c.error) : c.textStrong;
    final iconColor = widget.danger
        ? (_hover ? c.onAccent : c.error)
        : c.textMuted;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: widget.onTap,
        child: Container(
          height: 32,
          padding: const EdgeInsets.symmetric(horizontal: 10),
          decoration: BoxDecoration(
            color: _hover ? hoverBg : UiColors.transparent,
            borderRadius: BorderRadius.circular(tokens.xs),
          ),
          child: Row(
            children: [
              Icon(widget.icon, size: 15, color: iconColor),
              const SizedBox(width: 9),
              Expanded(
                child: Text(
                  widget.label,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w500,
                    color: fg,
                  ),
                ),
              ),
              if (widget.trailing != null)
                Text(
                  widget.trailing!,
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
            ],
          ),
        ),
      ),
    );
  }
}

class _PopoverRow extends StatefulWidget {
  const _PopoverRow({super.key, required this.child, required this.onTap});

  final Widget child;
  final VoidCallback onTap;

  @override
  State<_PopoverRow> createState() => _PopoverRowState();
}

class _PopoverRowState extends State<_PopoverRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: widget.onTap,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
          decoration: BoxDecoration(
            color: _hover ? c.hoverOverlay : UiColors.transparent,
            borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
          ),
          child: widget.child,
        ),
      ),
    );
  }
}
