import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../bar/app_brain_popover.dart';
import 'window_models.dart';

part 'window_chrome_floating.dart';
part 'window_chrome_controls.dart';

export 'window_models.dart';
export 'window_testing_menu.dart';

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

  void _rebuild(VoidCallback fn) => setState(fn);

  Widget _buildSpatialCardChrome(UiColors c, DesktopWindowState w) {
    return Row(
      children: [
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

        Expanded(
          child: widget.tabs.length > 1
              ? WindowTabStrip(tabs: widget.tabs)
              : const SizedBox.shrink(),
        ),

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

