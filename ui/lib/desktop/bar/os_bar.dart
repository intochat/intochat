import 'dart:ui';

import 'package:flutter/material.dart' hide Focus;
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/ino_orb_v2.dart';
import 'sovereign_control_center_popover.dart';

part 'os_bar_dock.dart';
part 'os_bar_tray.dart';

const double kOsBarHeight = IcFoundation.osBarHeight;

class OsBar extends StatelessWidget {
  const OsBar({
    super.key,
    this.barLayout = BarLayout.floatingGlass,
    this.apps = const [],
    this.totalAppsCount,
    this.openAppIds = const {'ino'},
    this.workingAppIds = const {},
    this.focusedAppId = 'ino',
    this.paletteOpen = false,
    this.allAppsOpen = false,
    this.showingDesktop = false,
    this.notifications = 0,
    this.presence,
    this.tokensToday = 0,
    this.computeSummary,
    this.showDock = true,
    this.showBarNotifications = true,
    this.showBarCompute = true,
    this.showBarClock = true,
    this.onTogglePalette,
    this.onToggleAllApps,
    this.onToggleShowDesktop,
    this.onLaunchApp,
    this.onHoldToTalkChanged,
    this.onSecondaryTapApp,
    this.onHoverTooltip,
    this.onOpenNotifications,
    this.onOpenCompute,
    this.onOpenClock,
    this.sovereignHardware,
    this.sovereignHardwareOpen = false,
    this.onOpenSovereignHardware,
    this.pinVaultStatus,
    this.profileMenu,
    this.statusChip,
  });

  final BarLayout barLayout;
  final List<SmartAppTileSpec> apps;
  final int? totalAppsCount;
  final Set<String> openAppIds;
  final Set<String> workingAppIds;
  final String? focusedAppId;
  final bool paletteOpen;
  final bool allAppsOpen;
  final bool showingDesktop;
  final int notifications;

  /// Ino's presence; a dot in its colour shows beside the bell while smart mode is on.
  final PresenceState? presence;
  final int tokensToday;
  final ComputeSummary? computeSummary;
  final bool showDock;
  final bool showBarNotifications;
  final bool showBarCompute;
  final bool showBarClock;
  final VoidCallback? onTogglePalette;
  final VoidCallback? onToggleAllApps;
  final VoidCallback? onToggleShowDesktop;
  final ValueChanged<String>? onLaunchApp;
  /// Fired when the user holds/releases the pinned Ino button for push-to-talk.
  final ValueChanged<bool>? onHoldToTalkChanged;
  final void Function(String appId, Offset globalPos)? onSecondaryTapApp;
  final void Function(String? label, double anchorX)? onHoverTooltip;
  final VoidCallback? onOpenNotifications;
  final VoidCallback? onOpenCompute;
  final VoidCallback? onOpenClock;
  final SovereignHardwareController? sovereignHardware;
  final bool sovereignHardwareOpen;
  final VoidCallback? onOpenSovereignHardware;
  final PinVaultStatusSnapshot? pinVaultStatus;
  final Widget? profileMenu;

  /// A compact status chip docked at the start of the status tray (the guest
  /// TTL and `Save My Brain`), so nothing floats over window title bars.
  final Widget? statusChip;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final barHeight = tokens.osBarHeight;
    final isPill =
        barLayout == BarLayout.floatingGlass ||
        barLayout == BarLayout.compactPill;
    final activeApps = apps
        .where((spec) => spec.id == 'ino' || openAppIds.contains(spec.id))
        .toList(growable: false);

    final innerRow = SizedBox(
      height: barHeight,
      child: Stack(
        alignment: Alignment.center,
        children: [
          Align(
            alignment: Alignment.centerLeft,
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                _PinnedInoBarButton(
                  key: const ValueKey('os-bar-pinned-ino'),
                  presence: presence ?? PresenceState.idle,
                  focused: focusedAppId == 'ino',
                  onSummon: () => onLaunchApp?.call('ino'),
                  onHoldToTalkChanged: onHoldToTalkChanged,
                ),
                const SizedBox(width: 4),
                _BarButton(
                  key: const ValueKey('os-bar-palette'),
                  tooltip: 'Search or ask  ⌘K',
                  selected: paletteOpen,
                  onTap: onTogglePalette ?? () {},
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(
                        LucideIcons.command,
                        size: 16,
                        color: paletteOpen ? c.accent : c.textStrong,
                      ),
                      const SizedBox(width: 6),
                      const UiKeyCap.flat('⌘K'),
                    ],
                  ),
                ),
                if (onToggleAllApps != null) ...[
                  const SizedBox(width: 4),
                  _BarButton(
                    key: const ValueKey('os-bar-all-apps'),
                    tooltip: 'All Apps (${totalAppsCount ?? apps.length})',
                    selected: allAppsOpen,
                    onTap: onToggleAllApps!,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          LucideIcons.layoutGrid,
                          size: 16,
                          color: allAppsOpen ? c.accent : c.textBody,
                        ),
                        const SizedBox(width: 6),
                        Text(
                          'All Apps',
                          style: UiType.textStyle(
                            12.5,
                            weight: FontWeight.w600,
                            color: allAppsOpen ? c.textStrong : c.textBody,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
                if (onToggleShowDesktop != null) ...[
                  const SizedBox(width: 4),
                  _BarButton(
                    key: const ValueKey('os-bar-show-desktop'),
                    tooltip: 'Home',
                    selected: showingDesktop,
                    onTap: onToggleShowDesktop!,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          LucideIcons.brainCircuit,
                          size: 16,
                          color: showingDesktop ? c.accent : c.textBody,
                        ),
                        const SizedBox(width: 6),
                        Text(
                          'Brain',
                          style: UiType.textStyle(
                            12.5,
                            weight: FontWeight.w600,
                            color: showingDesktop ? c.textStrong : c.textBody,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ],
            ),
          ),
          if (showDock)
            SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  for (final spec in activeApps)
                    UiHeroShellWrapper(
                      sharedElementKey: 'app-tile:${spec.id}',
                      child: _DockAppItem(
                        key: ValueKey('dock-item-${spec.id}'),
                        spec: spec,
                        isOpen: openAppIds.contains(spec.id),
                        isWorking: workingAppIds.contains(spec.id),
                        isFocused: focusedAppId == spec.id,
                        onTap: () => onLaunchApp?.call(spec.id),
                        onSecondaryTapDown: (d) =>
                            onSecondaryTapApp?.call(spec.id, d.globalPosition),
                        onHoverChange: (hover, globalX) => onHoverTooltip?.call(
                          hover ? '${spec.name} (${spec.neuronUri})' : null,
                          globalX,
                        ),
                      ),
                    ),
                ],
              ),
            ),
          Align(
            alignment: Alignment.centerRight,
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (statusChip case final Widget chip) ...[
                    chip,
                    const SizedBox(width: 6),
                  ],
                  if (pinVaultStatus case final PinVaultStatusSnapshot pv
                      when pv.entries.isNotEmpty) ...[
                    _PinVaultTrayChip(snapshot: pv),
                    const SizedBox(width: 6),
                  ],
                  if (sovereignHardware
                      case final SovereignHardwareController hw)
                    SovereignHardwareTrayPill(
                      controller: hw,
                      selected: sovereignHardwareOpen,
                      onTap: onOpenSovereignHardware ?? () {},
                    ),
                  const SizedBox(width: 4),
                  _StatusTray(
                    notifications: notifications,
                    presence: presence,
                    tokensToday: tokensToday,
                    computeSummary: computeSummary,
                    showNotifications: showBarNotifications,
                    showCompute: showBarCompute,
                    showClock: showBarClock,
                    onOpenNotifications: onOpenNotifications,
                    onOpenCompute: onOpenCompute,
                    onOpenClock: onOpenClock,
                    profileMenu: profileMenu,
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
    );

    if (isPill) {
      return RepaintBoundary(
        child: Padding(
          padding: EdgeInsets.symmetric(
            horizontal: barLayout == BarLayout.compactPill ? 64 : 16,
            vertical: 2,
          ),
          child: ClipRRect(
            borderRadius: BorderRadius.circular(UiTokens.of(context).pill),
            child: BackdropFilter(
              filter: ImageFilter.blur(
                sigmaX: c.blurSigma > 0 ? c.blurSigma : 18,
                sigmaY: c.blurSigma > 0 ? c.blurSigma : 18,
              ),
              child: Container(
                decoration: BoxDecoration(
                  color: c.chrome,
                  borderRadius: BorderRadius.circular(
                    UiTokens.of(context).pill,
                  ),
                  border: Border.all(
                    color: c.isGlass ? c.specularBorder : c.chromeBorder,
                  ),
                  boxShadow: UiShadows.md(c),
                ),
                padding: const EdgeInsets.symmetric(horizontal: 10),
                child: innerRow,
              ),
            ),
          ),
        ),
      );
    }

    return RepaintBoundary(
      child: ClipRect(
        child: BackdropFilter(
          filter: ImageFilter.blur(sigmaX: 16, sigmaY: 16),
          child: Container(
            decoration: BoxDecoration(
              color: c.chrome,
              border: barLayout == BarLayout.splitTop
                  ? Border(bottom: BorderSide(color: c.chromeBorder))
                  : Border(top: BorderSide(color: c.chromeBorder)),
            ),
            padding: const EdgeInsets.symmetric(horizontal: 10),
            child: innerRow,
          ),
        ),
      ),
    );
  }
}

/// Floating centered glass dock for [BarLayout.splitTop] when open apps are
/// hosted separately from the top system bar.
