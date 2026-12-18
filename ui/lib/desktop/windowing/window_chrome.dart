import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../bar/app_brain_popover.dart';
import 'window_models.dart';

export 'window_models.dart';
export 'window_testing_menu.dart';

/// Shared window header bar supporting both [WindowChromeVariant.floating] and
/// [WindowChromeVariant.spatialCard] chrome layouts.
///
/// Centralises double-tap-to-zoom pointer timing, drag-to-move gestures,
/// reload spin animation, sandbox status pill rendering, and action dispatch
/// through [DesktopWindowActions].
class WindowHeaderBar extends StatefulWidget {
  const WindowHeaderBar({
    super.key,
    required this.variant,
    required this.actions,
    required this.focused,
    required this.zoomed,
    required this.canMove,
    required this.desk,
    required this.menuOpen,
    required this.onToggleMenu,
    this.tabs = const [],
    this.onMoveDelta,
  });

  final WindowChromeVariant variant;
  final DesktopWindowActions actions;
  final bool focused;
  final bool zoomed;
  final bool canMove;
  final Size desk;
  final bool menuOpen;
  final VoidCallback onToggleMenu;
  final List<DesktopTabSpec> tabs;
  final ValueChanged<Offset>? onMoveDelta;

  @override
  State<WindowHeaderBar> createState() => _WindowHeaderBarState();
}

class _WindowHeaderBarState extends State<WindowHeaderBar>
    with SingleTickerProviderStateMixin {
  bool _hoverTrafficLights = false;
  late final AnimationController _spinController = AnimationController(
    vsync: this,
  );

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _spinController.duration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 600),
    );
  }

  DateTime _lastPointerDown = DateTime(0);
  Offset _lastPointerPos = Offset.zero;

  DesktopWindowState get _window => widget.actions.window;

  @override
  void dispose() {
    _spinController.dispose();
    super.dispose();
  }

  void _onPointerDown(PointerDownEvent e) {
    final now = DateTime.now();
    final quick =
        now.difference(_lastPointerDown) < const Duration(milliseconds: 350);
    final near = (e.position - _lastPointerPos).distance < 6;
    _lastPointerDown = now;
    _lastPointerPos = e.position;
    if (quick && near && !_hoverTrafficLights && !widget.menuOpen) {
      _lastPointerDown = DateTime(0);
      widget.actions.toggleZoom();
    } else {
      widget.actions.focus();
    }
  }

  void _triggerReload({bool hard = false}) {
    _spinController.duration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 600),
    );
    _spinController.forward(from: 0);
    if (hard) {
      widget.actions.hardRestartSandbox(context);
    } else {
      widget.actions.reload();
    }
  }

  void _showAppBrain(DesktopWindowState w) {
    widget.actions.focus();
    final telemetry = BrainSessionScope.readOf(context)?.brainTelemetry;
    showDialog<void>(
      context: context,
      barrierColor: UiColors.transparent,
      builder: (_) => Dialog(
        child: AppBrainPopover(
          appId: w.appId,
          title: w.title,
          neuronUri: w.neuronUri,
          dataSource: telemetry,
          tabs: [
            for (final tab in widget.tabs)
              (key: tab.key, label: tab.label, selected: tab.selected),
          ],
        ),
      ),
    );
  }

  void _snapToHalf({required bool left}) {
    final w = _window;
    widget.actions.focus();
    if (w.zoomed) w.toggleZoom();
    final halfW = ((widget.desk.width - 36) / 2).clamp(
      320.0,
      widget.desk.width,
    );
    final fullH = (widget.desk.height - 24).clamp(260.0, widget.desk.height);
    final x = left
        ? 12.0
        : (widget.desk.width - halfW - 12).clamp(12.0, widget.desk.width);
    w.setBounds(Rect.fromLTWH(x, 12, halfW, fullH));
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final w = _window;
    final isFloating = widget.variant == WindowChromeVariant.floating;

    return Listener(
      onPointerDown: _onPointerDown,
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onPanStart: widget.canMove ? (_) => widget.actions.focus() : null,
        onPanUpdate: widget.canMove
            ? (d) {
                if (widget.onMoveDelta != null) {
                  widget.onMoveDelta!(d.delta);
                } else {
                  w.moveBy(d.delta, widget.desk);
                }
              }
            : null,
        child: Container(
          height: isFloating
              ? UiTokens.of(context).titleBarHeight
              : kSpatialCardHeaderHeight,
          decoration: BoxDecoration(
            color: widget.focused ? c.titleBarFocused : c.titleBarBlurred,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          padding: EdgeInsets.symmetric(horizontal: isFloating ? 14 : 10),
          child: isFloating
              ? _buildFloatingChrome(c, w)
              : _buildSpatialCardChrome(c, w),
        ),
      ),
    );
  }

  Widget _buildFloatingChrome(UiColors c, DesktopWindowState w) {
    return Stack(
      alignment: Alignment.center,
      children: [
        // Left: three 12px traffic lights, 8px apart
        Align(
          alignment: Alignment.centerLeft,
          child: MouseRegion(
            onEnter: (_) => setState(() => _hoverTrafficLights = true),
            onExit: (_) => setState(() => _hoverTrafficLights = false),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                _TrafficLight(
                  key: ValueKey('window-close-btn-${w.id}'),
                  color: c.error,
                  active: widget.focused || _hoverTrafficLights,
                  glyph: LucideIcons.x,
                  showGlyph: _hoverTrafficLights,
                  label: 'Close',
                  onTap: widget.actions.close,
                ),
                const SizedBox(width: 8),
                _TrafficLight(
                  key: ValueKey('window-minimize-btn-${w.id}'),
                  color: c.working,
                  active: widget.focused || _hoverTrafficLights,
                  glyph: LucideIcons.minus,
                  showGlyph: _hoverTrafficLights,
                  label: 'Minimise',
                  onTap: widget.actions.minimize,
                ),
                const SizedBox(width: 8),
                _TrafficLight(
                  key: ValueKey('window-zoom-btn-${w.id}'),
                  color: c.done,
                  active: widget.focused || _hoverTrafficLights,
                  glyph: widget.zoomed
                      ? LucideIcons.minimize2
                      : LucideIcons.maximize2,
                  showGlyph: _hoverTrafficLights,
                  label: 'Zoom',
                  onTap: widget.actions.toggleZoom,
                ),
              ],
            ),
          ),
        ),
        // Centre: app icon + title 13/600 (+ optional sandbox status pill)
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 72),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (w.appStatus.status.isNotEmpty) ...[
                WindowStatusDot(window: w),
                const SizedBox(width: 7),
              ],
              IcAppIcon(appId: w.appId, accentHex: w.accentHex, size: 16),
              const SizedBox(width: 7),
              Flexible(
                child: Text(
                  w.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w600,
                    color: widget.focused ? c.textStrong : c.textMuted,
                  ),
                ),
              ),
              if (w.isPinned) ...[
                const SizedBox(width: 6),
                Tooltip(
                  message: 'Pinned on top',
                  child: Icon(
                    LucideIcons.pin,
                    key: ValueKey('window-pin-badge-${w.id}'),
                    size: 12,
                    color: c.accent,
                  ),
                ),
              ],
              if (w.sandboxStatusBadge != null) ...[
                const SizedBox(width: 6),
                TagPill(label: w.sandboxStatusBadge!, tone: TagTone.accent),
              ],
            ],
          ),
        ),
        // Right: single clean overflow menu (Apple-minimal receding chrome)
        Align(
          alignment: Alignment.centerRight,
          child: PopupMenuButton<String>(
            key: ValueKey('window-settings-btn-${w.id}'),
            tooltip: 'Window actions',
            padding: EdgeInsets.zero,
            splashRadius: 14,
            color: c.chrome,
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(UiTokens.of(context).card),
              side: BorderSide(color: c.borderHairline),
            ),
            onSelected: (value) {
              switch (value) {
                case 'snap-left':
                  _snapToHalf(left: true);
                case 'snap-right':
                  _snapToHalf(left: false);
                case 'pin':
                  widget.actions.togglePin();
                case 'reload':
                  _triggerReload(hard: false);
                case 'hard-reload':
                  _triggerReload(hard: true);
                case 'brain':
                  _showAppBrain(w);
                case 'options':
                  widget.onToggleMenu();
              }
            },
            itemBuilder: (context) => [
              if (widget.canMove) ...[
                PopupMenuItem(
                  value: 'snap-left',
                  height: 34,
                  child: Row(
                    children: [
                      Icon(LucideIcons.panelLeft, size: 14, color: c.textMuted),
                      const SizedBox(width: 10),
                      Text(
                        'Snap Left',
                        style: UiType.textStyle(12.5, color: c.textStrong),
                      ),
                    ],
                  ),
                ),
                PopupMenuItem(
                  value: 'snap-right',
                  height: 34,
                  child: Row(
                    children: [
                      Icon(
                        LucideIcons.panelRight,
                        size: 14,
                        color: c.textMuted,
                      ),
                      const SizedBox(width: 10),
                      Text(
                        'Snap Right',
                        style: UiType.textStyle(12.5, color: c.textStrong),
                      ),
                    ],
                  ),
                ),
                const PopupMenuDivider(height: 8),
              ],
              PopupMenuItem(
                value: 'pin',
                height: 34,
                child: Row(
                  children: [
                    Icon(
                      w.isPinned ? LucideIcons.pinOff : LucideIcons.pin,
                      size: 14,
                      color: w.isPinned ? c.accent : c.textMuted,
                    ),
                    const SizedBox(width: 10),
                    Text(
                      w.isPinned ? 'Unpin Window' : 'Pin on Top',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              PopupMenuItem(
                value: 'reload',
                height: 34,
                child: Row(
                  children: [
                    Icon(LucideIcons.rotateCw, size: 14, color: c.textMuted),
                    const SizedBox(width: 10),
                    Text(
                      'Reload',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              PopupMenuItem(
                value: 'hard-reload',
                height: 34,
                child: Row(
                  children: [
                    Icon(LucideIcons.refreshCcw, size: 14, color: c.textMuted),
                    const SizedBox(width: 10),
                    Text(
                      'Hard Restart',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              const PopupMenuDivider(height: 8),
              PopupMenuItem(
                value: 'brain',
                height: 34,
                child: Row(
                  children: [
                    Icon(LucideIcons.activity, size: 14, color: c.textMuted),
                    const SizedBox(width: 10),
                    Text(
                      'App Inspector',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
              PopupMenuItem(
                value: 'options',
                height: 34,
                child: Row(
                  children: [
                    Icon(
                      LucideIcons.slidersHorizontal,
                      size: 14,
                      color: c.textMuted,
                    ),
                    const SizedBox(width: 10),
                    Text(
                      'Window Options…',
                      style: UiType.textStyle(12.5, color: c.textStrong),
                    ),
                  ],
                ),
              ),
            ],
            child: Container(
              width: 24,
              height: 24,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: widget.menuOpen
                    ? c.accent.withValues(alpha: 0.14)
                    : UiColors.transparent,
                borderRadius: BorderRadius.circular(6),
              ),
              child: Icon(
                LucideIcons.moreHorizontal,
                size: 14,
                color: widget.menuOpen ? c.accent : c.textMuted,
              ),
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildSpatialCardChrome(UiColors c, DesktopWindowState w) {
    return Row(
      children: [
        // 1. Left Cluster: App Identity + Options Menu Button
        GestureDetector(
          key: ValueKey('window-settings-btn-${w.id}'),
          onTap: widget.onToggleMenu,
          child: MouseRegion(
            cursor: SystemMouseCursors.click,
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 4),
              decoration: BoxDecoration(
                color: widget.menuOpen ? c.surfaceSunk : UiColors.transparent,
                borderRadius: BorderRadius.circular(
                  UiTokens.of(context).button,
                ),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (w.appStatus.status.isNotEmpty) ...[
                    WindowStatusDot(window: w),
                    const SizedBox(width: 6),
                  ],
                  IcAppIcon(appId: w.appId, accentHex: w.accentHex, size: 19),
                  const SizedBox(width: 8),
                  Text(
                    w.title,
                    style: UiType.textStyle(
                      12.5,
                      weight: widget.focused
                          ? FontWeight.w700
                          : FontWeight.w600,
                      color: widget.focused ? c.textStrong : c.textBody,
                    ),
                  ),
                  if (w.sandboxStatusBadge != null) ...[
                    const SizedBox(width: 6),
                    TagPill(label: w.sandboxStatusBadge!, tone: TagTone.accent),
                  ],
                  const SizedBox(width: 4),
                  Icon(
                    widget.menuOpen
                        ? LucideIcons.chevronUp
                        : LucideIcons.chevronDown,
                    size: 13,
                    color: widget.focused ? c.textMuted : c.textSubtle,
                  ),
                ],
              ),
            ),
          ),
        ),

        // 2. Middle Slot: Context Tabs (if multiple) or fluid space
        Expanded(
          child: widget.tabs.length > 1
              ? WindowTabStrip(tabs: widget.tabs)
              : const SizedBox.shrink(),
        ),

        // 3. Right Cluster: Reload, Pin, Zoom, Close
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            WindowChromeActionButton(
              key: ValueKey('window-reload-btn-${w.id}'),
              tooltip: 'Reload viewport (long-press for hard restart)',
              icon: LucideIcons.rotateCw,
              spinAnimation: _spinController,
              color: c.textMuted,
              size: 28,
              iconSize: 15,
              onTap: () => _triggerReload(hard: false),
              onLongPress: () => _triggerReload(hard: true),
            ),
            const SizedBox(width: 4),
            WindowChromeActionButton(
              key: ValueKey('window-pin-btn-${w.id}'),
              tooltip: w.isPinned
                  ? 'Unpin from canvas'
                  : 'Pin to canvas (locks location)',
              icon: w.isPinned ? LucideIcons.pinOff : LucideIcons.pin,
              active: w.isPinned,
              color: w.isPinned ? c.accent : c.textMuted,
              size: 28,
              iconSize: 15,
              onTap: widget.actions.togglePin,
            ),
            const SizedBox(width: 4),
            WindowChromeActionButton(
              key: ValueKey('window-zoom-btn-${w.id}'),
              tooltip: widget.zoomed ? 'Restore size' : 'Maximize',
              icon: widget.zoomed
                  ? LucideIcons.minimize2
                  : LucideIcons.maximize2,
              color: c.textMuted,
              size: 28,
              iconSize: 15,
              onTap: widget.actions.toggleZoom,
            ),
            const SizedBox(width: 4),
            WindowChromeActionButton(
              key: ValueKey('window-close-btn-${w.id}'),
              tooltip: 'Close window',
              icon: LucideIcons.x,
              color: c.error,
              hoverColor: c.error.withValues(alpha: 0.15),
              size: 28,
              iconSize: 15,
              onTap: widget.actions.close,
            ),
          ],
        ),
      ],
    );
  }
}

/// Standalone horizontal tab strip rendered inline inside spatial card headers
/// or as a dedicated `34px` bar below floating window title bars.
class WindowTabStrip extends StatelessWidget {
  const WindowTabStrip({
    super.key,
    required this.tabs,
    this.showBarContainer = false,
  });

  final List<DesktopTabSpec> tabs;
  final bool showBarContainer;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final strip = SingleChildScrollView(
      scrollDirection: Axis.horizontal,
      padding: const EdgeInsets.symmetric(horizontal: 8),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          for (final t in tabs)
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 2),
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: GestureDetector(
                  onTap: t.onTap,
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 4,
                    ),
                    decoration: BoxDecoration(
                      color: t.selected ? c.surfaceSunk : UiColors.transparent,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).pill,
                      ),
                      border: t.selected
                          ? Border.all(color: c.borderInput)
                          : null,
                    ),
                    child: Text(
                      t.label,
                      style: UiType.textStyle(
                        11.5,
                        weight: t.selected ? FontWeight.w600 : FontWeight.w400,
                        color: t.selected ? c.textStrong : c.textMuted,
                      ),
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    );

    if (!showBarContainer) return strip;

    return Container(
      height: 34,
      decoration: BoxDecoration(
        color: c.surfaceSunk.withValues(alpha: 0.45),
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      alignment: Alignment.centerLeft,
      child: strip,
    );
  }
}

/// Shared hoverable icon button used by both floating window title bars and
/// spatial card headers.
class WindowChromeActionButton extends StatefulWidget {
  const WindowChromeActionButton({
    super.key,
    required this.tooltip,
    required this.icon,
    required this.color,
    required this.onTap,
    this.onLongPress,
    this.active = false,
    this.hoverColor,
    this.spinAnimation,
    this.size = 28.0,
    this.iconSize = 15.0,
  });

  final String tooltip;
  final IconData icon;
  final Color color;
  final VoidCallback onTap;
  final VoidCallback? onLongPress;
  final bool active;
  final Color? hoverColor;
  final Animation<double>? spinAnimation;
  final double size;
  final double iconSize;

  @override
  State<WindowChromeActionButton> createState() =>
      _WindowChromeActionButtonState();
}

class _WindowChromeActionButtonState extends State<WindowChromeActionButton> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    Widget iconWidget = Icon(
      widget.icon,
      size: widget.iconSize,
      color: widget.active
          ? widget.color
          : (_hover ? c.textStrong : widget.color),
    );

    if (widget.spinAnimation != null) {
      iconWidget = RotationTransition(
        turns: widget.spinAnimation!,
        child: iconWidget,
      );
    }

    return Tooltip(
      message: widget.tooltip,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          onLongPress: widget.onLongPress,
          child: Container(
            width: widget.size,
            height: widget.size,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: widget.active
                  ? widget.color.withValues(alpha: 0.14)
                  : (_hover
                        ? (widget.hoverColor ?? c.surfaceSunk)
                        : UiColors.transparent),
              borderRadius: BorderRadius.circular(UiTokens.of(context).button),
            ),
            child: iconWidget,
          ),
        ),
      ),
    );
  }
}

/// The title bar's status: an icon (connected, working, failing), never a
/// coloured dot; hovering says why.
class WindowStatusDot extends StatelessWidget {
  const WindowStatusDot({super.key, required this.window});

  final DesktopWindowState window;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final status = window.appStatus;
    final (icon, color) = uiStatusLook(nodeToneOf(status.status), c);
    return Tooltip(
      message: status.label,
      child: Semantics(
        identifier: 'window-status-${window.id}',
        label: status.label.isEmpty ? status.status : status.label,
        child: Icon(
          icon,
          key: ValueKey('window-status-dot-${window.id}'),
          size: 14,
          color: color,
        ),
      ),
    );
  }
}

class _TrafficLight extends StatelessWidget {
  const _TrafficLight({
    super.key,
    required this.color,
    required this.active,
    required this.glyph,
    required this.showGlyph,
    required this.label,
    required this.onTap,
  });

  final Color color;
  final bool active;
  final IconData glyph;
  final bool showGlyph;
  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Semantics(
      button: true,
      label: label,
      child: GestureDetector(
        onTap: onTap,
        onDoubleTap: () {},
        child: MouseRegion(
          cursor: SystemMouseCursors.click,
          child: Container(
            width: 12,
            height: 12,
            decoration: BoxDecoration(
              color: active ? color : c.borderInput,
              shape: BoxShape.circle,
            ),
            child: showGlyph
                ? Icon(
                    glyph,
                    size: 8,
                    color: UiColors.of(context).ink.withValues(alpha: 0.7),
                  )
                : null,
          ),
        ),
      ),
    );
  }
}
