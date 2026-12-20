part of '../desktop_overlays.dart';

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

