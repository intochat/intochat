import 'dart:math' as math;
import 'dart:ui';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../guest/guest_status_pill.dart';
import 'os_bar.dart';
import 'sovereign_control_center_popover.dart';
import '../launcher/app_catalog_launcher.dart';

part 'popovers/bar_popover_chrome.dart';
part 'popovers/notifications_and_dock_popovers.dart';
part 'desktop_overlays_switcher.dart';
part 'popovers/bar_popover_widgets.dart';

part 'popovers/dock_context_menu_popover.dart';

bool resolveIsGuestSession({
  bool? isGuest,
  bool? isEphemeral,
  bool? clientIsGuest,
  String? principalId,
  String? brainId,
}) {
  if (isGuest != null) return isGuest;
  if (isEphemeral != null) return isEphemeral;
  if (clientIsGuest != null) return clientIsGuest;
  if (principalId != null && principalId.isNotEmpty) {
    return principalId.startsWith('try-');
  }
  return brainId?.startsWith('try-') ?? false;
}

enum DesktopPopoverKind {
  none,
  clock,
  tokens,
  notifications,
  dockMenu,
  sovereignHardware,
}

@immutable
class DesktopGuestChromeConfig {
  const DesktopGuestChromeConfig({
    required this.showPill,
    this.remaining,
    this.onSaveBrain,
    this.useSafeArea = false,
  });

  final bool showPill;
  final Duration? remaining;
  final VoidCallback? onSaveBrain;
  final bool useSafeArea;
}

@immutable
class DesktopPopoverOverlayConfig {
  const DesktopPopoverOverlayConfig({
    required this.kind,
    required this.screen,
    required this.barLayout,
    required this.anchorX,
    required this.notificationsCount,
    required this.notifications,
    required this.notificationsLoaded,
    required this.notificationsLoading,
    required this.pinnedAppIds,
    required this.windows,
    required this.onClose,
    required this.onOpenSettings,
    required this.onOpenComputeSettings,
    required this.onMarkNotificationRead,
    required this.onMarkAllNotificationsRead,
    required this.onClearNotifications,
    required this.onFocusWindow,
    required this.onNewWindowForApp,
    required this.onTogglePinApp,
    required this.onQuitApp,
    this.dockAppId,
    this.dockAppTitle,
    this.tokensToday = 0,
    this.computeSummary,
    this.computeLoading = false,
    this.sovereignHardware,
    this.backdropTop = 0,
    this.backdropBottom = kOsBarHeight,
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
  final VoidCallback onOpenSettings;
  final VoidCallback onOpenComputeSettings;
  final ValueChanged<String> onMarkNotificationRead;
  final VoidCallback onMarkAllNotificationsRead;
  final VoidCallback onClearNotifications;
  final ValueChanged<String> onFocusWindow;
  final ValueChanged<String> onNewWindowForApp;
  final ValueChanged<String> onTogglePinApp;
  final ValueChanged<String> onQuitApp;
  final double backdropTop;
  final double backdropBottom;
}

@immutable
class DesktopWindowSwitcherConfig {
  const DesktopWindowSwitcherConfig({
    required this.windows,
    required this.selectedIndex,
    required this.onSelectWindow,
    required this.onCancel,
  });

  final List<DesktopWindowSummary> windows;
  final int selectedIndex;
  final ValueChanged<DesktopWindowSummary> onSelectWindow;
  final VoidCallback onCancel;
}

class DesktopChromeOverlayHost extends StatefulWidget {
  const DesktopChromeOverlayHost({
    super.key,
    this.presenceLayer,
    this.popover,
    this.windowSwitcher,
    this.allAppsOpen = false,
    this.launcherApps = const [],
    this.onCloseAllApps,
    this.onLaunchApp,
    this.onLaunchCreativeStudio,
    this.guestChrome,
  });

  final Widget? presenceLayer;
  final DesktopPopoverOverlayConfig? popover;
  final DesktopWindowSwitcherConfig? windowSwitcher;
  final bool allAppsOpen;
  final List<SmartAppTileSpec> launcherApps;
  final VoidCallback? onCloseAllApps;
  final ValueChanged<String>? onLaunchApp;
  final ValueChanged<String>? onLaunchCreativeStudio;
  final DesktopGuestChromeConfig? guestChrome;

  @override
  State<DesktopChromeOverlayHost> createState() =>
      _DesktopChromeOverlayHostState();
}

class _DesktopChromeOverlayHostState extends State<DesktopChromeOverlayHost> {
  @override
  Widget build(BuildContext context) {
    final popover = widget.popover;
    final hasPopover =
        popover != null && popover.kind != DesktopPopoverKind.none;
    final switcher = widget.windowSwitcher;
    final hasSwitcher = switcher != null && switcher.windows.isNotEmpty;
    final hasPresence = widget.presenceLayer != null;
    final hasAllApps = widget.allAppsOpen;
    final guest = widget.guestChrome;
    final hasGuest = guest != null && guest.showPill;

    if (!hasPresence &&
        !hasPopover &&
        !hasSwitcher &&
        !hasAllApps &&
        !hasGuest) {
      return const SizedBox.shrink();
    }

    return Stack(
      clipBehavior: Clip.none,
      children: [
        if (hasPresence) Positioned.fill(child: widget.presenceLayer!),
        if (hasPopover) ...[
          Positioned(
            left: 0,
            right: 0,
            top: popover.backdropTop,
            bottom: popover.backdropBottom,
            child: GestureDetector(
              behavior: HitTestBehavior.opaque,
              onTap: popover.onClose,
            ),
          ),
          DesktopBarPopover(
            kind: popover.kind,
            screen: popover.screen,
            barLayout: popover.barLayout,
            anchorX: popover.anchorX,
            dockAppId: popover.dockAppId,
            dockAppTitle: popover.dockAppTitle,
            tokensToday: popover.tokensToday,
            computeSummary: popover.computeSummary,
            computeLoading: popover.computeLoading,
            sovereignHardware: popover.sovereignHardware,
            notificationsCount: popover.notificationsCount,
            notifications: popover.notifications,
            notificationsLoaded: popover.notificationsLoaded,
            notificationsLoading: popover.notificationsLoading,
            pinnedAppIds: popover.pinnedAppIds,
            windows: popover.windows,
            onClose: popover.onClose,
            onOpenSettings: popover.onOpenSettings,
            onOpenComputeSettings: popover.onOpenComputeSettings,
            onMarkNotificationRead: popover.onMarkNotificationRead,
            onMarkAllNotificationsRead: popover.onMarkAllNotificationsRead,
            onClearNotifications: popover.onClearNotifications,
            onFocusWindow: popover.onFocusWindow,
            onNewWindowForApp: popover.onNewWindowForApp,
            onTogglePinApp: popover.onTogglePinApp,
            onQuitApp: popover.onQuitApp,
          ),
        ],
        if (hasSwitcher)
          Positioned.fill(
            child: AltBacktickWindowSwitcher(
              windows: switcher.windows,
              selectedIndex: switcher.selectedIndex.clamp(
                0,
                switcher.windows.length - 1,
              ),
              onSelectWindow: switcher.onSelectWindow,
              onCancel: switcher.onCancel,
            ),
          ),
        if (hasAllApps)
          Positioned.fill(
            child: AllAppsLauncherOverlay(
              apps: widget.launcherApps,
              onClose: widget.onCloseAllApps ?? () {},
              onLaunchApp: widget.onLaunchApp ?? (_) {},
              onLaunchCreativeStudio: widget.onLaunchCreativeStudio,
            ),
          ),
        if (hasGuest)
          Positioned.fill(
            child: GuestChromeOverlay(
              showPill: guest.showPill,
              remaining: guest.remaining,
              onSaveBrain: guest.onSaveBrain,
              useSafeArea: guest.useSafeArea,
            ),
          ),
      ],
    );
  }
}

@immutable
