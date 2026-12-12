import 'package:flutter/material.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/mix/mix_tokens.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../core/focus_stops.dart';
import '../core/style.dart';

/// Canonical `naked_ui` (`NakedButton`) + `Mix 2.5` square icon button
/// (`FigCraft` `Control/IconButton`, `DESIGN.md` §11.2):
/// - `28px` standard / `24px` compact, `sm` (`8px`) corner radius
/// - `active` toggle state (`accentTint` surface + `accent` glyph)
/// - `Stop` + `SelectionRing` keyboard-first navigation
/// - Warm Ink & Paper / dark-mode styled tooltip
final class UiMixIconButton extends StatelessWidget {
  const UiMixIconButton({
    super.key,
    required this.icon,
    required this.onPressed,
    this.iconSize = 16,
    this.iconColor,
    this.tooltip,
    this.size = 28,
    this.active = false,
    this.enabled = true,
    this.focusNode,
    this.style = const UiStyleData(tone: 'subtle', paddingX: 6, paddingY: 6),
    this.semanticsId,
  });

  final IconData icon;
  final VoidCallback? onPressed;
  final double iconSize;
  final Color? iconColor;
  final String? tooltip;
  final double size;
  final bool active;
  final bool enabled;
  final FocusNode? focusNode;
  final UiStyleData style;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final isInteractive = enabled && onPressed != null;

    Widget button = Stop(
      onActivate: isInteractive ? onPressed : null,
      builder: (context, stopView) => NakedButton(
        focusNode: focusNode,
        enabled: isInteractive,
        onPressed: isInteractive ? onPressed : null,
        semanticLabel: tooltip,
        builder: (context, buttonState, _) {
          final hovered = buttonState.isHovered && isInteractive;
          final pressed = buttonState.isPressed && isInteractive;
          final focused = buttonState.isFocused && isInteractive;
          final resolved = style.resolve(
            hovered: hovered,
            pressed: pressed,
            focused: focused,
          );
          final radius = resolved.radius ?? tokens.radiusSmall;
          final hasToneOverride =
              (pressed && style.press?.tone != null) ||
              (hovered && style.hover?.tone != null) ||
              (focused && style.focus?.tone != null);
          final bg = !isInteractive
              ? (active
                    ? colors.accentTint.withValues(alpha: 0.45)
                    : Colors.transparent)
              : active
              ? UiMixTokens.accentTint()
              : hasToneOverride
              ? UiStyleMapper.resolveToneBackgroundToken(resolved.tone)
              : pressed
              ? colors.selectedOverlay
              : hovered
              ? colors.hoverOverlay
              : Colors.transparent;

          final fg =
              iconColor ??
              (active
                  ? colors.accent
                  : hovered && isInteractive
                  ? colors.textStrong
                  : colors.textMuted);

          return SelectionRing(
            on: focused || stopView.selected,
            radius: radius,
            child: AnimatedScale(
              scale: resolved.scale ?? (pressed ? 0.94 : 1.0),
              duration: resolved.motion.duration,
              curve: resolved.motion.curve,
              child: Box(
                style: BoxStyler()
                    .width(size)
                    .height(size)
                    .color(bg)
                    .borderRadius(BorderRadiusGeometryMix.circular(radius))
                    .animate(
                      AnimationConfig.curve(
                        duration: resolved.motion.duration,
                        curve: resolved.motion.curve,
                      ),
                    ),
                child: Center(
                  child: Icon(
                    icon,
                    size: iconSize,
                    color: isInteractive ? fg : fg.withValues(alpha: 0.45),
                  ),
                ),
              ),
            ),
          );
        },
      ),
    );

    final tip = tooltip?.trim();
    if (tip != null && tip.isNotEmpty) {
      button = Tooltip(
        message: tip,
        waitDuration: tokens.hintDelay,
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        decoration: BoxDecoration(
          color: colors.isDark ? colors.surfaceCard : colors.surfaceInk,
          borderRadius: BorderRadius.circular(tokens.xs),
          border: colors.isDark
              ? Border.all(color: colors.borderHairline)
              : null,
          boxShadow: UiShadows.sm(colors.surfaceInk),
        ),
        textStyle: UiType.textStyle(
          12,
          weight: FontWeight.w500,
          color: colors.isDark ? colors.textStrong : colors.onInk,
        ),
        child: button,
      );
    }

    if (semanticsId == null) return button;
    return Semantics(identifier: semanticsId, child: button);
  }
}
