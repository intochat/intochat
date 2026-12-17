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

/// Canonical Day-0 guest/ephemeral session check shared by `WorkspaceApp`
/// and `LiveDesktopShell`.
///
/// Explicit [isGuest], [isEphemeral], or [clientIsGuest] overrides take
/// precedence when non-null; otherwise falls back to [principalId] `try-`
/// prefix, or [brainId] `try-` prefix when no principal or session flag exists.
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

/// Configuration for the shared Day-0 guest chip (`GuestStatusPill`) hosted
/// by [DesktopChromeOverlayHost] on shells without an OS bar.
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

/// Configuration for the expanded OS Bar popover layer hosted by
/// [DesktopChromeOverlayHost].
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

/// Configuration for the `Alt+\`` MRU window switcher overlay hosted by
/// [DesktopChromeOverlayHost].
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

/// Canonical overlay host shared by `LiveDesktopShell`, `DesktopAdaptiveShell`,
/// and `WorkspaceApp`.
///
/// Unifies popover backdrop + [DesktopBarPopover], [AltBacktickWindowSwitcher],
/// optional presence layer, [AllAppsLauncherOverlay], and
/// [GuestChromeOverlay] (including owned download modal open/close & Escape
/// handling) in one place.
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
class DesktopWindowSummary {
  const DesktopWindowSummary({
    required this.windowId,
    required this.numericId,
    required this.appId,
    required this.title,
    this.minimized = false,
    this.isPinned = true,
  });

  final String windowId;
  final int numericId;
  final String appId;
  final String title;
  final bool minimized;
  final bool isPinned;
}

/// `Alt+\`` (`⌥\``) visual MRU window thumbnail switcher with `IcAppIcon` previews.
class AltBacktickWindowSwitcher extends StatelessWidget {
  const AltBacktickWindowSwitcher({
    super.key,
    required this.windows,
    required this.selectedIndex,
    required this.onSelectWindow,
    required this.onCancel,
  });

  final List<DesktopWindowSummary> windows;
  final int selectedIndex;
  final ValueChanged<DesktopWindowSummary> onSelectWindow;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    if (windows.isEmpty) return const SizedBox.shrink();
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return GestureDetector(
      key: const ValueKey('desktop-window-switcher'),
      behavior: HitTestBehavior.opaque,
      onTap: onCancel,
      child: ColoredBox(
        color: c.scrim,
        child: Center(
          child: UiFadeThroughTransition(
            contentKey: 'window-switcher',
            child: ClipRRect(
              borderRadius: BorderRadius.circular(tokens.panel),
              child: BackdropFilter(
                filter: ImageFilter.blur(sigmaX: 30, sigmaY: 30),
                child: Container(
                  padding: const EdgeInsets.all(14),
                  decoration: BoxDecoration(
                    color: c.chrome,
                    borderRadius: BorderRadius.circular(tokens.panel),
                    border: Border.all(
                      color: c.isGlass ? c.specularBorder : c.chromeBorder,
                    ),
                    boxShadow: UiShadows.xl(c),
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      SingleChildScrollView(
                        scrollDirection: Axis.horizontal,
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            for (var i = 0; i < windows.length; i++) ...[
                              if (i > 0) const SizedBox(width: 10),
                              _WindowThumb(
                                window: windows[i],
                                selected: i == selectedIndex,
                                onTap: () => onSelectWindow(windows[i]),
                              ),
                            ],
                          ],
                        ),
                      ),
                      const SizedBox(height: 10),
                      Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          const UiKeyCap.flat('⌥`'),
                          const SizedBox(width: 6),
                          Text(
                            'Release ⌥ to switch  ·  ',
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                          const UiKeyCap.flat('Esc'),
                          const SizedBox(width: 5),
                          Text(
                            'to cancel',
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _WindowThumb extends StatefulWidget {
  const _WindowThumb({
    required this.window,
    required this.selected,
    required this.onTap,
  });

  final DesktopWindowSummary window;
  final bool selected;
  final VoidCallback onTap;

  @override
  State<_WindowThumb> createState() => _WindowThumbState();
}

class _WindowThumbState extends State<_WindowThumb> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final sel = widget.selected;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        onTap: widget.onTap,
        child: Container(
          width: 168,
          padding: const EdgeInsets.all(10),
          decoration: BoxDecoration(
            color: sel
                ? c.accentTint
                : (_hover ? c.surfaceSunk : c.surfaceCard),
            borderRadius: BorderRadius.circular(UiTokens.of(context).card),
            border: Border.all(
              color: sel ? c.accent : c.borderHairline,
              width: sel ? 2 : 1,
            ),
          ),
          child: Column(
            children: [
              Container(
                height: 92,
                decoration: BoxDecoration(
                  color: c.surfacePage,
                  borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Column(
                  children: [
                    Container(
                      height: 16,
                      padding: const EdgeInsets.symmetric(horizontal: 6),
                      decoration: BoxDecoration(
                        color: sel ? c.titleBarFocused : c.titleBarBlurred,
                        borderRadius: BorderRadius.vertical(
                          top: Radius.circular(UiTokens.of(context).sm - 1),
                        ),
                      ),
                      child: Row(
                        children: [
                          Container(
                            width: 5,
                            height: 5,
                            decoration: BoxDecoration(
                              color: sel ? c.error : c.borderInput,
                              shape: BoxShape.circle,
                            ),
                          ),
                          const SizedBox(width: 3),
                          Container(
                            width: 5,
                            height: 5,
                            decoration: BoxDecoration(
                              color: sel ? c.working : c.borderInput,
                              shape: BoxShape.circle,
                            ),
                          ),
                          const SizedBox(width: 3),
                          Container(
                            width: 5,
                            height: 5,
                            decoration: BoxDecoration(
                              color: sel ? c.done : c.borderInput,
                              shape: BoxShape.circle,
                            ),
                          ),
                          const SizedBox(width: 6),
                          Expanded(
                            child: Text(
                              widget.window.title,
                              overflow: TextOverflow.ellipsis,
                              style: UiType.textStyle(11.5, color: c.textMuted),
                            ),
                          ),
                        ],
                      ),
                    ),
                    Expanded(
                      child: Center(
                        child: IcAppIcon(appId: widget.window.appId, size: 30),
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 8),
              Text(
                widget.window.title,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  12.5,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
