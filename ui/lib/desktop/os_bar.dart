import 'dart:ui';

import 'package:flutter/material.dart' hide Focus;
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

const double kOsBarHeight = 48.0;

/// The small identity swatch shared by the OS-bar button and the appearance
/// menu rows: the preset's accent over its own surface, ringed by the hairline.
class AppearancePresetSwatch extends StatelessWidget {
  const AppearancePresetSwatch({
    super.key,
    required this.preset,
    this.size = 12,
  });

  final IcStylePreset preset;
  final double size;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final presetColors = UiColors.forPreset(preset, dark: c.isDark);
    return Container(
      width: size,
      height: size,
      decoration: BoxDecoration(
        shape: BoxShape.circle,
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [presetColors.accent, presetColors.surface],
        ),
        border: Border.all(color: c.borderHairline),
      ),
    );
  }
}

/// Adaptive `36px` OS bar supporting `Floating Glass Bar`, `Classic Bottom Bar`,
/// `Split Top + Dock`, and `Compact Pill` with live app indicators, working
/// pulse badges, compute token counter (`tnum`), connection status,
/// notifications, and clock.
class OsBar extends StatelessWidget {
  const OsBar({
    super.key,
    this.barLayout = BarLayout.floatingGlass,
    this.stylePreset = IcStylePreset.warmPaper,
    this.appearanceMode = ThemeMode.system,
    this.appearanceMenuOpen = false,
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
    this.connected = true,
    this.onTogglePalette,
    this.onToggleAllApps,
    this.onToggleShowDesktop,
    this.onOpenAppearanceMenu,
    this.onLaunchApp,
    this.onSecondaryTapApp,
    this.onHoverTooltip,
    this.onOpenSettings,
    this.onOpenNotifications,
    this.onOpenCompute,
    this.onOpenClock,
    this.profileMenu,
    this.statusChip,
  });

  final BarLayout barLayout;
  final IcStylePreset stylePreset;
  final ThemeMode appearanceMode;
  final bool appearanceMenuOpen;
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
  final bool connected;
  final VoidCallback? onTogglePalette;
  final VoidCallback? onToggleAllApps;
  final VoidCallback? onToggleShowDesktop;
  final VoidCallback? onOpenAppearanceMenu;
  final ValueChanged<String>? onLaunchApp;
  final void Function(String appId, Offset globalPos)? onSecondaryTapApp;
  final void Function(String? label, double anchorX)? onHoverTooltip;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onOpenNotifications;
  final VoidCallback? onOpenCompute;
  final VoidCallback? onOpenClock;
  final Widget? profileMenu;

  /// A compact status chip docked at the start of the status tray (the guest
  /// TTL and `Save My Brain`), so nothing floats over window title bars.
  final Widget? statusChip;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final isPill =
        barLayout == BarLayout.floatingGlass ||
        barLayout == BarLayout.compactPill;
    final activeApps = apps
        .where((spec) => openAppIds.contains(spec.id))
        .toList(growable: false);

    final innerRow = SizedBox(
      height: kOsBarHeight,
      child: Stack(
        alignment: Alignment.center,
        children: [
          Align(
            alignment: Alignment.centerLeft,
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                _BarButton(
                  key: const ValueKey('os-bar-palette'),
                  tooltip: 'Search or ask  ⌘K',
                  selected: paletteOpen,
                  onTap: onTogglePalette ?? () {},
                  child: Icon(
                    LucideIcons.command,
                    size: 16,
                    color: c.textStrong,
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
                          size: 14,
                          color: allAppsOpen ? c.accent : c.textBody,
                        ),
                        const SizedBox(width: 5),
                        Text(
                          'All Apps',
                          style: UiType.textStyle(
                            11.5,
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
                          size: 14,
                          color: showingDesktop ? c.accent : c.textBody,
                        ),
                        const SizedBox(width: 5),
                        Text(
                          'Brain',
                          style: UiType.textStyle(
                            11.5,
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
                    _DockAppItem(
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
                  _StatusTray(
                    stylePreset: stylePreset,
                    appearanceMode: appearanceMode,
                    appearanceMenuOpen: appearanceMenuOpen,
                    notifications: notifications,
                    presence: presence,
                    tokensToday: tokensToday,
                    computeSummary: computeSummary,
                    connected: connected,
                    showNotifications: showBarNotifications,
                    showCompute: showBarCompute,
                    showClock: showBarClock,
                    onOpenAppearanceMenu: onOpenAppearanceMenu,
                    onOpenNotifications: onOpenNotifications,
                    onOpenCompute: onOpenCompute,
                    onOpenSettings: onOpenSettings,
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
class OsFloatingDock extends StatelessWidget {
  const OsFloatingDock({
    super.key,
    required this.apps,
    this.openAppIds = const {},
    this.workingAppIds = const {},
    this.focusedAppId,
    this.onLaunchApp,
    this.onSecondaryTapApp,
    this.onHoverTooltip,
  });

  final List<SmartAppTileSpec> apps;
  final Set<String> openAppIds;
  final Set<String> workingAppIds;
  final String? focusedAppId;
  final ValueChanged<String>? onLaunchApp;
  final void Function(String appId, Offset globalPos)? onSecondaryTapApp;
  final void Function(String? label, double anchorX)? onHoverTooltip;

  @override
  Widget build(BuildContext context) {
    final activeApps = apps
        .where((spec) => openAppIds.contains(spec.id))
        .toList(growable: false);
    if (activeApps.isEmpty) return const SizedBox.shrink();
    final c = UiColors.of(context);
    return RepaintBoundary(
      key: const ValueKey('os-floating-dock'),
      child: ClipRRect(
        borderRadius: BorderRadius.circular(UiTokens.of(context).pill),
        child: BackdropFilter(
          filter: ImageFilter.blur(
            sigmaX: c.blurSigma > 0 ? c.blurSigma : 18,
            sigmaY: c.blurSigma > 0 ? c.blurSigma : 18,
          ),
          child: Container(
            height: kOsBarHeight - 4,
            padding: const EdgeInsets.symmetric(horizontal: 10),
            decoration: BoxDecoration(
              color: c.chrome,
              borderRadius: BorderRadius.circular(UiTokens.of(context).pill),
              border: Border.all(
                color: c.isGlass ? c.specularBorder : c.chromeBorder,
              ),
              boxShadow: UiShadows.md(c),
            ),
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  for (final spec in activeApps)
                    _DockAppItem(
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
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _DockAppItem extends StatefulWidget {
  const _DockAppItem({
    super.key,
    required this.spec,
    required this.isOpen,
    required this.isWorking,
    required this.isFocused,
    required this.onTap,
    this.onSecondaryTapDown,
    this.onHoverChange,
  });

  final SmartAppTileSpec spec;
  final bool isOpen;
  final bool isWorking;
  final bool isFocused;
  final VoidCallback onTap;
  final GestureTapDownCallback? onSecondaryTapDown;
  final void Function(bool hover, double globalX)? onHoverChange;

  @override
  State<_DockAppItem> createState() => _DockAppItemState();
}

class _DockAppItemState extends State<_DockAppItem> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 2),
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (e) {
          setState(() => _hover = true);
          widget.onHoverChange?.call(true, e.position.dx);
        },
        onExit: (e) {
          setState(() => _hover = false);
          widget.onHoverChange?.call(false, e.position.dx);
        },
        child: Tooltip(
          message: '${widget.spec.name} (${widget.spec.neuronUri})',
          child: GestureDetector(
            onTap: widget.onTap,
            onSecondaryTapDown: widget.onSecondaryTapDown,
            child: AnimatedContainer(
              duration: UiTokens.of(context).fast,
              width: 34,
              height: 34,
              decoration: BoxDecoration(
                color: widget.isFocused
                    ? c.accentTint
                    : (_hover ? c.barHoverOverlay : UiColors.transparent),
                borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
              ),
              child: Stack(
                alignment: Alignment.center,
                children: [
                  AnimatedScale(
                    scale: _hover ? 1.15 : 1.0,
                    duration: UiTokens.of(context).fast,
                    curve: UiTokens.of(context).ease,
                    child: IcAppIcon(
                      appId: widget.spec.id,
                      icon: widget.spec.icon,
                      accentHex: widget.spec.accentHex,
                      size: 22,
                    ),
                  ),
                  if (widget.isWorking)
                    Positioned(
                      right: 2,
                      top: 2,
                      child: Container(
                        width: 6,
                        height: 6,
                        decoration: BoxDecoration(
                          color: c.working,
                          shape: BoxShape.circle,
                        ),
                      ),
                    ),
                  if (widget.isOpen)
                    Positioned(
                      bottom: 1,
                      child: Container(
                        width: widget.isFocused ? 8 : 4,
                        height: 2,
                        decoration: BoxDecoration(
                          color: widget.isFocused ? c.accent : c.textStrong,
                          borderRadius: BorderRadius.circular(1),
                        ),
                      ),
                    ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _StatusTray extends StatelessWidget {
  const _StatusTray({
    required this.stylePreset,
    this.appearanceMode = ThemeMode.system,
    this.appearanceMenuOpen = false,
    required this.notifications,
    this.presence,
    required this.tokensToday,
    this.computeSummary,
    required this.connected,
    this.showNotifications = true,
    this.showCompute = true,
    this.showClock = true,
    this.onOpenAppearanceMenu,
    this.onOpenNotifications,
    this.onOpenCompute,
    this.onOpenSettings,
    this.onOpenClock,
    this.profileMenu,
  });

  final IcStylePreset stylePreset;
  final ThemeMode appearanceMode;
  final bool appearanceMenuOpen;
  final int notifications;
  final PresenceState? presence;
  final int tokensToday;
  final ComputeSummary? computeSummary;
  final bool connected;
  final bool showNotifications;
  final bool showCompute;
  final bool showClock;

  String _computePillLabel() {
    if (tokensToday >= 1000) {
      return '${(tokensToday / 1000).toStringAsFixed(1)}k';
    }
    if (tokensToday > 0) return '$tokensToday';
    final spent = computeSummary?.spentMicros ?? 0;
    if (spent > 0) {
      final dollars = spent / 1e6;
      return '\$${dollars.toStringAsFixed(4).replaceFirst(RegExp(r'\.?0+$'), '')}';
    }
    return '0';
  }

  final VoidCallback? onOpenAppearanceMenu;
  final VoidCallback? onOpenNotifications;
  final VoidCallback? onOpenCompute;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onOpenClock;
  final Widget? profileMenu;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final now = DateTime.now();
    final clock =
        '${now.hour.toString().padLeft(2, '0')}:${now.minute.toString().padLeft(2, '0')}';

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        if (onOpenAppearanceMenu != null) ...[
          _BarButton(
            key: const ValueKey('os-bar-appearance'),
            tooltip: 'Appearance',
            semanticsLabel:
                'Appearance: ${stylePreset.label}, ${appearanceMode.appearanceLabel}',
            expanded: appearanceMenuOpen,
            selected: appearanceMenuOpen,
            onTap: onOpenAppearanceMenu!,
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                AppearancePresetSwatch(preset: stylePreset, size: 10),
                const SizedBox(width: 6),
                ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 104),
                  child: Text(
                    stylePreset.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    softWrap: false,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: c.textBody,
                    ),
                  ),
                ),
                const SizedBox(width: 3),
                Icon(
                  appearanceMenuOpen
                      ? LucideIcons.chevronUp
                      : LucideIcons.chevronDown,
                  size: 12,
                  color: c.textMuted,
                ),
              ],
            ),
          ),
          const SizedBox(width: 4),
        ],
        if (showCompute)
          _BarButton(
            key: const ValueKey('os-bar-compute'),
            tooltip: 'Compute & usage today',
            onTap: onOpenCompute ?? () {},
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(LucideIcons.zap, size: 13, color: c.accent),
                const SizedBox(width: 4),
                Text(
                  _computePillLabel(),
                  style: UiType.textStyle(
                    11.5,
                    weight: FontWeight.w600,
                    color: c.textBody,
                    tnum: true,
                  ),
                ),
              ],
            ),
          ),
        const SizedBox(width: 4),
        _BarButton(
          tooltip: 'Settings',
          onTap: onOpenSettings ?? () {},
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Container(
                width: 7,
                height: 7,
                decoration: BoxDecoration(
                  color: connected ? c.done : c.working,
                  shape: BoxShape.circle,
                ),
              ),
            ],
          ),
        ),
        const SizedBox(width: 4),
        if (presence case final state?) ...[
          Tooltip(
            message: 'Ino: ${state.name}',
            child: Container(
              key: const ValueKey('os-bar-presence-dot'),
              width: 8,
              height: 8,
              decoration: BoxDecoration(
                color: switch (state.name) {
                  'idle' => Colors.blueGrey.shade400,
                  'working' || 'thinking' => Colors.blue.shade600,
                  'acting' || 'speaking' => Colors.teal.shade600,
                  'needsYou' || 'attention' => Colors.amber.shade700,
                  'error' => Colors.red.shade600,
                  _ => Colors.blueGrey.shade500,
                },
                shape: BoxShape.circle,
              ),
            ),
          ),
          const SizedBox(width: 4),
        ],
        if (showNotifications)
          _BarButton(
            key: const ValueKey('os-bar-notifications'),
            tooltip: 'Notifications',
            onTap: onOpenNotifications ?? () {},
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(LucideIcons.bell, size: 14, color: c.textBody),
                if (notifications > 0) ...[
                  const SizedBox(width: 4),
                  Container(
                    constraints: const BoxConstraints(minWidth: 15),
                    height: 15,
                    padding: const EdgeInsets.symmetric(horizontal: 4),
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: c.accent,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).pill,
                      ),
                    ),
                    child: Text(
                      '$notifications',
                      style: UiType.textStyle(
                        12,
                        weight: FontWeight.w700,
                        color: c.onAccent,
                        tnum: true,
                      ),
                    ),
                  ),
                ],
              ],
            ),
          ),
        const SizedBox(width: 4),
        if (showClock)
          _BarButton(
            key: const ValueKey('os-bar-clock'),
            tooltip: 'Calendar & Schedule',
            onTap: onOpenClock ?? () {},
            child: Text(
              clock,
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.textStrong,
                tnum: true,
              ),
            ),
          ),
        if (profileMenu != null) ...[
          const SizedBox(width: 4),
          SizedBox(height: 32, child: profileMenu!),
        ],
      ],
    );
  }
}

class _BarButton extends StatefulWidget {
  const _BarButton({
    super.key,
    required this.child,
    required this.onTap,
    this.tooltip,
    this.semanticsLabel,
    this.expanded,
    this.selected = false,
  });

  final Widget child;
  final VoidCallback onTap;
  final String? tooltip;
  final String? semanticsLabel;
  final bool? expanded;
  final bool selected;

  @override
  State<_BarButton> createState() => _BarButtonState();
}

class _BarButtonState extends State<_BarButton> {
  bool _hover = false;
  bool _focused = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final button = FocusableActionDetector(
      mouseCursor: SystemMouseCursors.click,
      onShowFocusHighlight: (focused) => setState(() => _focused = focused),
      shortcuts: const {
        SingleActivator(LogicalKeyboardKey.enter): ActivateIntent(),
        SingleActivator(LogicalKeyboardKey.space): ActivateIntent(),
      },
      actions: {
        ActivateIntent: CallbackAction<ActivateIntent>(
          onInvoke: (_) {
            widget.onTap();
            return null;
          },
        ),
      },
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: UiTokens.of(context).fast,
            height: 32,
            padding: const EdgeInsets.symmetric(horizontal: 8),
            decoration: BoxDecoration(
              color: widget.selected
                  ? c.accentTint
                  : (_hover ? c.barHoverOverlay : UiColors.transparent),
              borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
              border: _focused ? Border.all(color: c.focus) : null,
            ),
            alignment: Alignment.center,
            child: widget.child,
          ),
        ),
      ),
    );
    final labeled = Semantics(
      button: true,
      excludeSemantics: true,
      label: widget.semanticsLabel ?? widget.tooltip,
      expanded: widget.expanded,
      child: button,
    );
    if (widget.tooltip == null) return labeled;
    return Tooltip(message: widget.tooltip!, child: labeled);
  }
}
