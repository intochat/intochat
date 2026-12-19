import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../actions/button.dart';
import '../feedback/key_cap.dart';
import '../actions/icon_button.dart';
import '../surfaces/surface.dart';

/// Ghost square icon button (`28×28`, `radiusSmall` corners) delegating directly
/// to canonical [UiMixIconButton] (`DESIGN.md` §11.2).
final class UiGhostIconButton extends StatelessWidget {
  const UiGhostIconButton({
    super.key,
    required this.icon,
    required this.label,
    this.onPressed,
    this.focusNode,
  });

  final IconData icon;
  final String label;
  final VoidCallback? onPressed;
  final FocusNode? focusNode;

  @override
  Widget build(BuildContext context) {
    return UiMixIconButton(
      icon: icon,
      tooltip: label,
      onPressed: onPressed,
      focusNode: focusNode,
      size: 28,
      iconSize: uiIconSize,
    );
  }
}

/// Pure headless popover menu primitive (`FigCraft` `Overlay/Menu`, `DESIGN.md` §10.6)
/// built on `NakedMenu<int>` + `NakedMenuItem<int>` + `Mix 2.5` `BoxStyler`
/// (zero Material `MenuAnchor` / `MenuItemButton` dependency):
/// - `236px` chrome menu surface, `5px` outer padding, `10px` (`controlRadius`) corners
/// - `32px` rows with `6px` (`xs`) corners, solid `accent` + `onAccent` hover highlight
///   (or solid `error` + white on destructive actions)
/// - Optional trailing shortcut `UiKeyCap.flat(...)`
/// - Escape or outside tap closes the menu and restores focus to the trigger.
final class UiMenu extends StatefulWidget {
  const UiMenu({
    super.key,
    required this.node,
    required this.action,
    this.reference,
  });

  final Map<Object?, Object?> node;
  final VoidCallback? Function(Map<Object?, Object?> node) action;
  final Widget Function(Map<Object?, Object?> node)? reference;

  @override
  State<UiMenu> createState() => _UiMenuState();
}

class _UiMenuState extends State<UiMenu> {
  final _trigger = FocusNode(debugLabel: 'ui menu trigger');
  final _controller = MenuController();

  void _closeAfterFrame() => WidgetsBinding.instance.addPostFrameCallback((_) {
    if (mounted && _controller.isOpen) _controller.close();
  });

  @override
  void dispose() {
    _trigger.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final node = widget.node;
    final action = widget.action;
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final text = node['text'] as String? ?? '';
    final icon = node['icon'] as String?;
    final glyph = icon == null ? null : uiIcon(icon);
    final children = (node['children'] as List<Object?>? ?? const [])
        .whereType<Map<Object?, Object?>>()
        .take(512)
        .toList();

    final callbacks = <int, VoidCallback>{};
    final items = <Widget>[];
    for (var i = 0; i < children.length; i++) {
      final child = children[i];
      switch (child['kind']) {
        case 1:
          final cb = action(child);
          if (cb != null) callbacks[i] = cb;
          items.add(_UiMenuItem(index: i, node: child, enabled: cb != null));
        case 5 when widget.reference != null:
          items.add(
            Focus(
              canRequestFocus: false,
              skipTraversal: true,
              onKeyEvent: (_, event) {
                if (event is KeyDownEvent &&
                    (event.logicalKey == LogicalKeyboardKey.enter ||
                        event.logicalKey == LogicalKeyboardKey.numpadEnter ||
                        event.logicalKey == LogicalKeyboardKey.space)) {
                  _closeAfterFrame();
                }
                return KeyEventResult.ignored;
              },
              child: Listener(
                behavior: HitTestBehavior.translucent,
                onPointerUp: (_) => _closeAfterFrame(),
                child: Align(
                  alignment: AlignmentDirectional.centerStart,
                  child: widget.reference!(child),
                ),
              ),
            ),
          );
        case 5:
          break;
        case 12:
          items.add(
            Container(
              height: 1,
              margin: const EdgeInsets.symmetric(vertical: 5, horizontal: 4),
              color: c.hairline,
            ),
          );
        default:
          items.add(
            Padding(
              padding: const EdgeInsets.fromLTRB(10, 7, 10, 3),
              child: Text(
                (child['text'] as String? ?? '').toUpperCase(),
                style: type.menuLabel,
              ),
            ),
          );
      }
    }

    final shadows = UiShadows.lg(uiKitShadowBase(context));

    return NakedMenu<int>(
      controller: _controller,
      triggerFocusNode: _trigger,
      openOnTap: false,
      positioning: const OverlayPositionConfig(
        side: OverlaySide.bottom,
        alignment: OverlayAlignment.start,
        sideOffset: 4,
      ),
      onSelected: (idx) => callbacks[idx]?.call(),
      overlayBuilder: (context, _) => DefaultTextStyle.merge(
        style: type.menuItem,
        child: Box(
          style: BoxStyler()
              .width(236)
              .padding(EdgeInsetsGeometryMix.all(5))
              .color(c.surfaceElevated)
              .borderRadius(
                BorderRadiusGeometryMix.circular(tokens.controlRadius),
              )
              .border(
                BoxBorderMix.all(BorderSideMix.color(c.borderInput).width(1.0)),
              )
              .shadows([
                for (final s in shadows)
                  BoxShadowMix(
                    color: s.color,
                    blurRadius: s.blurRadius,
                    spreadRadius: s.spreadRadius,
                    offset: s.offset,
                  ),
              ]),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: items,
          ),
        ),
      ),
      builder: (context, _, _) {
        void toggle() =>
            _controller.isOpen ? _controller.close() : _controller.open();
        return glyph != null
            ? UiGhostIconButton(
                icon: glyph,
                label: text,
                onPressed: toggle,
                focusNode: _trigger,
              )
            : UiMixButton.preset(
                label: text,
                style: UiMixButtonStyle.ghost,
                onPressed: toggle,
                focusNode: _trigger,
              );
      },
    );
  }
}

class _UiMenuItem extends StatelessWidget {
  const _UiMenuItem({
    required this.index,
    required this.node,
    required this.enabled,
  });

  final int index;
  final Map<Object?, Object?> node;
  final bool enabled;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final type = UiType.of(context);
    final label = node['text'] as String? ?? '';
    final icon = node['icon'] as String?;
    final shortcut = node['shortcut'] as String?;
    final tone = (node['tone'] as String? ?? '').trim().toLowerCase();
    final styleStr = (node['style'] as String? ?? '').trim().toLowerCase();
    final isDanger =
        tone == 'error' ||
        tone == 'danger' ||
        styleStr == 'danger' ||
        styleStr == 'dangerprimary';
    final glyph = icon == null ? null : uiIcon(icon);

    return NakedMenuItem<int>(
      value: index,
      enabled: enabled,
      semanticLabel: label,
      builder: (context, state, _) {
        final lit = (state.isHovered || state.isFocused) && !state.isDisabled;
        final bg = lit ? (isDanger ? c.error : c.accent) : Colors.transparent;
        final fg = lit
            ? (isDanger ? Colors.white : c.onAccent)
            : (isDanger ? c.error : c.strong);
        final iconFg = lit
            ? (isDanger ? Colors.white : c.onAccent)
            : (isDanger ? c.error : c.muted);

        return Opacity(
          opacity: state.isDisabled ? 0.45 : 1.0,
          child: Box(
            style: BoxStyler()
                .height(32)
                .padding(EdgeInsetsGeometryMix.symmetric(horizontal: 10))
                .color(bg)
                .borderRadius(BorderRadiusGeometryMix.circular(tokens.xs)),
            child: Row(
              children: [
                if (glyph != null) ...[
                  Icon(glyph, size: 15, color: iconFg),
                  const SizedBox(width: 9),
                ],
                Expanded(
                  child: Text(
                    label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: type.menuItem.copyWith(color: fg),
                  ),
                ),
                if (shortcut != null && shortcut.trim().isNotEmpty) ...[
                  const SizedBox(width: 8),
                  UiKeyCap.flat(
                    shortcut.trim(),
                    foregroundOverride: lit ? fg.withValues(alpha: 0.9) : null,
                  ),
                ],
              ],
            ),
          ),
        );
      },
    );
  }
}
