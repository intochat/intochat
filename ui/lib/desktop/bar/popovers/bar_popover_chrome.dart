part of '../desktop_overlays.dart';

/// Unclipped hover tooltip rendered above the `48px` `OsBar`.
class BarTooltip extends StatelessWidget {
  const BarTooltip({
    super.key,
    required this.screen,
    required this.barLayout,
    this.label,
    this.anchorX = 0,
  });

  final Size screen;
  final BarLayout barLayout;
  final String? label;
  final double anchorX;

  @override
  Widget build(BuildContext context) {
    final text = label;
    if (text == null || text.isEmpty) return const SizedBox.shrink();
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final bottomOffset =
        tokens.osBarHeight +
        (barLayout == BarLayout.classicBottom ? 6.0 : 12.0);
    return Stack(
      children: [
        Positioned(
          left: (anchorX - 80).clamp(8.0, math.max(8.0, screen.width - 180.0)),
          bottom: bottomOffset,
          child: IgnorePointer(
            child: Container(
              key: const ValueKey('os-bar-tooltip'),
              height: 24,
              padding: const EdgeInsets.symmetric(horizontal: 8),
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: c.isDark ? c.surfaceCard : c.surfaceInk,
                borderRadius: BorderRadius.circular(tokens.xs),
                border: c.isDark ? Border.all(color: c.borderHairline) : null,
                boxShadow: UiShadows.sm(c),
              ),
              child: Text(
                text,
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w500,
                  color: c.isDark ? c.textStrong : c.onInk,
                ),
              ),
            ),
          ),
        ),
      ],
    );
  }
}

/// Acrylic flyout popover for Clock, Tokens & Compute, Notifications, and
/// Right-Click Dock Context Menu.
class DesktopBarPopover extends StatelessWidget {
  const DesktopBarPopover({
    super.key,
    required this.kind,
    required this.screen,
    required this.barLayout,
    this.anchorX = 0,
    this.dockAppId,
    this.dockAppTitle,
    this.tokensToday = 0,
    this.computeSummary,
    this.computeLoading = false,
    this.sovereignHardware,
    this.notificationsCount = 0,
    this.notifications = const [],
    this.notificationsLoaded = false,
    this.notificationsLoading = false,
    this.pinnedAppIds = const {},
    this.windows = const [],
    required this.onClose,
    this.onOpenSettings,
    this.onOpenComputeSettings,
    this.onClearNotifications,
    this.onMarkNotificationRead,
    this.onMarkAllNotificationsRead,
    this.onFocusWindow,
    this.onNewWindowForApp,
    this.onTogglePinApp,
    this.onQuitApp,
  });

  final DesktopPopoverKind kind;
  final Size screen;
  final BarLayout barLayout;
  final double anchorX;
  final String? dockAppId;
  final String? dockAppTitle;
  final int tokensToday;
  final ComputeSummary? computeSummary;
  final bool computeLoading;
  final SovereignHardwareController? sovereignHardware;
  final int notificationsCount;
  final List<OsNotificationItem> notifications;
  final bool notificationsLoaded;
  final bool notificationsLoading;
  final Set<String> pinnedAppIds;
  final List<DesktopWindowSummary> windows;
  final VoidCallback onClose;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onOpenComputeSettings;
  final VoidCallback? onClearNotifications;
  final ValueChanged<String>? onMarkNotificationRead;
  final VoidCallback? onMarkAllNotificationsRead;
  final ValueChanged<String>? onFocusWindow;
  final ValueChanged<String>? onNewWindowForApp;
  final ValueChanged<String>? onTogglePinApp;
  final ValueChanged<String>? onQuitApp;

  @override
  Widget build(BuildContext context) {
    if (kind == DesktopPopoverKind.none) return const SizedBox.shrink();
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    final (double width, Widget content, Key popoverKey) = switch (kind) {
      DesktopPopoverKind.clock => (
        300.0,
        const _ClockPopover(),
        const ValueKey('desktop-popover-clock'),
      ),
      DesktopPopoverKind.tokens => (
        320.0,
        _TokensPopover(
          tokensToday: tokensToday,
          computeSummary: computeSummary,
          loading: computeLoading,
          onOpenCompute: () {
            onClose();
            if (onOpenComputeSettings != null) {
              onOpenComputeSettings!();
            } else {
              onOpenSettings?.call();
            }
          },
        ),
        const ValueKey('desktop-popover-tokens'),
      ),
      DesktopPopoverKind.notifications => (
        360.0,
        _NotificationsPopover(
          notificationsCount: notificationsCount,
          notifications: notifications,
          loaded: notificationsLoaded,
          loading: notificationsLoading,
          onTapNotification: (item) {
            if (!item.read) {
              onMarkNotificationRead?.call(item.id);
            }
            onClose();
            if (item.actionUrl != null && item.actionUrl!.trim().isNotEmpty) {
              final session = BrainSessionScope.readOf(context);
              if (session != null) {
                session.activate(
                  OpenWindowActivation(uri: item.actionUrl!.trim()),
                );
                return;
              }
            }
            final targetApp = _extractAppId(item.sourceApp) ?? 'ino';
            for (final w in windows) {
              if (w.appId == targetApp) {
                onFocusWindow?.call(w.windowId);
                return;
              }
            }
            onNewWindowForApp?.call(targetApp);
          },
          onOpenSettings: () {
            onClose();
            onOpenSettings?.call();
          },
          onMarkAllRead: () {
            (onMarkAllNotificationsRead ?? onClearNotifications)?.call();
            onClose();
          },
          onClearAll: onClearNotifications,
        ),
        const ValueKey('desktop-popover-notifications'),
      ),
      DesktopPopoverKind.dockMenu => (
        240.0,
        _DockContextMenu(
          appId: dockAppId ?? 'ino',
          appTitle: dockAppTitle,
          isPinned: pinnedAppIds.contains(dockAppId ?? 'ino'),
          appWindows: [
            for (final w in windows)
              if (w.appId == (dockAppId ?? 'ino')) w,
          ],
          onFocusWindow: (winId) {
            onClose();
            onFocusWindow?.call(winId);
          },
          onNewWindow: () {
            final target = dockAppId ?? 'ino';
            onClose();
            onNewWindowForApp?.call(target);
          },
          onTogglePin: () {
            final target = dockAppId ?? 'ino';
            onTogglePinApp?.call(target);
            onClose();
          },
          onOpenSettings: () {
            onClose();
            onOpenSettings?.call();
          },
          onQuit: () {
            final target = dockAppId ?? 'ino';
            onClose();
            onQuitApp?.call(target);
          },
        ),
        const ValueKey('desktop-popover-dock-menu'),
      ),
      DesktopPopoverKind.sovereignHardware => (
        348.0,
        SovereignControlCenterPopover(
          controller: sovereignHardware ?? SovereignHardwareController.instance,
          onClose: onClose,
          onOpenSettings: onOpenSettings,
        ),
        const ValueKey('desktop-popover-sovereign-hardware'),
      ),
      DesktopPopoverKind.none => (
        0.0,
        const SizedBox.shrink(),
        const ValueKey('none'),
      ),
    };

    final double left = kind == DesktopPopoverKind.dockMenu
        ? (anchorX - width / 2).clamp(
            8.0,
            math.max(8.0, screen.width - width - 8.0),
          )
        : math.max(8.0, screen.width - width - 8.0);
    final anchorTop =
        barLayout == BarLayout.splitTop && kind != DesktopPopoverKind.dockMenu;
    final bottomOffset =
        tokens.osBarHeight +
        (barLayout == BarLayout.classicBottom ? 8.0 : 14.0);

    return Positioned(
      left: left,
      top: anchorTop ? tokens.osBarHeight + 8.0 : null,
      bottom: anchorTop ? null : bottomOffset,
      width: width,
      child: UiFadeThroughTransition(
        contentKey: popoverKey,
        child: ClipRRect(
          key: popoverKey,
          borderRadius: BorderRadius.circular(tokens.card),
          child: BackdropFilter(
            filter: ImageFilter.blur(sigmaX: 30, sigmaY: 30),
            child: Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: c.chrome,
                borderRadius: BorderRadius.circular(tokens.card),
                border: Border.all(
                  color: c.isGlass ? c.specularBorder : c.chromeBorder,
                ),
                boxShadow: UiShadows.xl(c),
              ),
              child: content,
            ),
          ),
        ),
      ),
    );
  }
}

class _ClockPopover extends StatelessWidget {
  const _ClockPopover();

  static const _weekdays = [
    'Monday',
    'Tuesday',
    'Wednesday',
    'Thursday',
    'Friday',
    'Saturday',
    'Sunday',
  ];

  static const _months = [
    'January',
    'February',
    'March',
    'April',
    'May',
    'June',
    'July',
    'August',
    'September',
    'October',
    'November',
    'December',
  ];

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final now = DateTime.now();
    final headerText =
        '${_weekdays[now.weekday - 1]}, ${now.day} ${_months[now.month - 1]}';
    final firstOfMonth = DateTime(now.year, now.month, 1);
    final startOffset = firstOfMonth.weekday - 1; // 0 = Mon .. 6 = Sun
    final daysInMonth = DateUtils.getDaysInMonth(now.year, now.month);
    final cells = <int?>[
      for (var i = 0; i < startOffset; i++) null,
      for (var d = 1; d <= daysInMonth; d++) d,
    ];
    while (cells.length % 7 != 0) {
      cells.add(null);
    }

    return Padding(
      padding: const EdgeInsets.all(6),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            headerText,
            style: UiType.textStyle(
              14,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 2),
          Text(
            '${_months[now.month - 1]} ${now.year} · DigitalBrain Schedule',
            style: UiType.textStyle(12, color: c.textMuted),
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              for (final d in const ['M', 'T', 'W', 'T', 'F', 'S', 'S'])
                Expanded(
                  child: Center(
                    child: Text(
                      d,
                      style: UiType.textStyle(
                        12,
                        weight: FontWeight.w600,
                        color: c.textSubtle,
                      ),
                    ),
                  ),
                ),
            ],
          ),
          const SizedBox(height: 4),
          for (var r = 0; r < cells.length ~/ 7; r++)
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 2),
              child: Row(
                children: [
                  for (var col = 0; col < 7; col++)
                    Expanded(
                      child: Builder(
                        builder: (_) {
                          final day = cells[r * 7 + col];
                          if (day == null) return const SizedBox(height: 26);
                          final today = day == now.day;
                          return Container(
                            height: 26,
                            alignment: Alignment.center,
                            decoration: BoxDecoration(
                              color: today ? c.accent : UiColors.transparent,
                              borderRadius: BorderRadius.circular(
                                UiTokens.of(context).xs,
                              ),
                            ),
                            child: Text(
                              '$day',
                              style: UiType.textStyle(
                                12,
                                weight: today
                                    ? FontWeight.w600
                                    : FontWeight.w400,
                                color: today ? c.onAccent : c.textBody,
                                tnum: true,
                              ),
                            ),
                          );
                        },
                      ),
                    ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class _TokensPopover extends StatelessWidget {
  const _TokensPopover({
    required this.tokensToday,
    this.computeSummary,
    this.loading = false,
    required this.onOpenCompute,
  });

  final int tokensToday;
  final ComputeSummary? computeSummary;
  final bool loading;
  final VoidCallback onOpenCompute;

  static String _fmt(int n) {
    final s = n.toString();
    final buf = StringBuffer();
    for (var i = 0; i < s.length; i++) {
      if (i > 0 && (s.length - i) % 3 == 0) buf.write(',');
      buf.write(s[i]);
    }
    return buf.toString();
  }

  static String _dollars(int micros) {
    final dollars = micros / 1e6;
    return '\$${dollars.toStringAsFixed(6).replaceFirst(RegExp(r'\.?0+$'), '')}';
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final summary = computeSummary;
    final rows = summary?.rows ?? const <ComputeRow>[];
    final totalCalls = rows.fold<int>(0, (sum, r) => sum + r.count);
    final headerValue = tokensToday > 0
        ? _fmt(tokensToday)
        : (summary != null && totalCalls > 0 ? '$totalCalls calls' : '0');

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(8, 4, 8, 6),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  'Tokens today',
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
              ),
              Text(
                headerValue,
                style: UiType.textStyle(
                  15,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                  tnum: true,
                ),
              ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(8, 0, 8, 8),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  summary != null ? 'Spent today · Balance' : 'Estimated cost',
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
              ),
              Text(
                summary != null
                    ? '${_dollars(summary.spentMicros)} · ${_dollars(summary.balanceMicros)}'
                    : 'Idle',
                style: UiType.textStyle(12, color: c.textMuted, tnum: true),
              ),
            ],
          ),
        ),
        const _PopoverDivider(),
        if (loading && summary == null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
            child: Text(
              'Loading compute usage…',
              style: UiType.textStyle(12, color: c.textMuted),
            ),
          )
        else if (rows.isEmpty)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
            child: Text(
              'No compute activity recorded today',
              style: UiType.textStyle(12, color: c.textMuted),
            ),
          )
        else
          for (final row in rows.take(5))
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 5),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      row.key,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12.5, color: c.textBody),
                    ),
                  ),
                  Text(
                    '${row.count} · ${_dollars(row.micros)}',
                    style: UiType.textStyle(12, color: c.textMuted, tnum: true),
                  ),
                ],
              ),
            ),
        const _PopoverDivider(),
        _PopoverItem(
          key: const ValueKey('popover-tokens-open-compute'),
          icon: LucideIcons.coins,
          label: 'Credits and usage',
          trailing: 'Compute',
          onTap: onOpenCompute,
        ),
      ],
    );
  }
}
