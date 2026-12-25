import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../core/focus_stops.dart';
import '../core/style.dart';
import '../overlays/tooltip.dart';

part 'button_parts.dart';

enum IcControlSize { sm, md, lg }

enum UiMixButtonStyle {
  primary,
  secondary,
  ghost,
  danger,
  link,
  soft,
  dangerPrimary,
}

typedef IcButtonVariant = UiMixButtonStyle;
typedef IcButton = UiMixButton;

final class UiMixButton extends StatelessWidget {
  const UiMixButton({
    super.key,
    required this.label,
    this.onPressed,
    this.style,
    this.preset = UiMixButtonStyle.primary,
    this.size,
    this.icon,
    this.iconData,
    this.leading,
    this.trailing,
    this.loading = false,
    this.enabled = true,
    this.compact = false,
    this.fullWidth = false,
    this.focusNode,
    this.tooltip,
    this.semanticsId,
    this.semanticsLabel,
    this.allowEllipsis = true,
  });

  const UiMixButton.preset({
    super.key,
    required this.label,
    this.onPressed,
    UiMixButtonStyle style = UiMixButtonStyle.primary,
    this.size,
    this.icon,
    this.iconData,
    this.leading,
    this.trailing,
    this.loading = false,
    this.enabled = true,
    this.compact = false,
    this.fullWidth = false,
    this.focusNode,
    this.tooltip,
    this.semanticsId,
    this.semanticsLabel,
    this.allowEllipsis = true,
  }) : preset = style,
       style = null;

  final String label;
  final VoidCallback? onPressed;

  final UiStyleData? style;

  final UiMixButtonStyle preset;

  final IcControlSize? size;

  final String? icon;

  final IconData? iconData;

  final Widget? leading;

  final Widget? trailing;

  final bool loading;

  final bool enabled;
  final bool compact;
  final bool fullWidth;
  final FocusNode? focusNode;
  final String? tooltip;
  final String? semanticsId;
  final String? semanticsLabel;
  final bool allowEllipsis;

  IcControlSize get _effectiveSize =>
      size ?? (compact ? IcControlSize.sm : IcControlSize.md);

  bool get _interactive => enabled && !loading && onPressed != null;

  double _heightFor(UiTokens tokens) => switch (_effectiveSize) {
    IcControlSize.sm => tokens.buttonSmallHeight,
    IcControlSize.md => tokens.buttonHeight,
    IcControlSize.lg => tokens.buttonLargeHeight,
  };

  double _hPadFor(UiTokens tokens) => switch (_effectiveSize) {
    IcControlSize.sm => tokens.controlPadXSm,
    IcControlSize.md => tokens.controlPadXMd,
    IcControlSize.lg => tokens.controlPadXMd + 4.0,
  };

  double get _fontSize => switch (_effectiveSize) {
    IcControlSize.sm => 13.0,
    IcControlSize.md => 13.0,
    IcControlSize.lg => 14.0,
  };

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final structuredStyle = style;
    if (structuredStyle != null) {
      return _buildStructured(context, c, tokens, structuredStyle);
    }

    final resolvedIcon =
        iconData ?? (icon != null && icon!.isNotEmpty ? uiIcon(icon!) : null);
    final targetHeight = _heightFor(tokens);
    final hPad = _hPadFor(tokens);

    final result = Stop(
      onActivate: _interactive ? onPressed : null,
      isDefault: preset == UiMixButtonStyle.primary,
      builder: (context, stopView) => Opacity(
        opacity: loading ? 0.85 : (_interactive ? 1.0 : 0.45),
        child: NakedButton(
          focusNode: focusNode,
          enabled: _interactive,
          onPressed: _interactive ? onPressed : null,
          semanticLabel: semanticsLabel,
          builder: (context, buttonState, _) {
            final hover = buttonState.isHovered && _interactive;
            final pressed = buttonState.isPressed && _interactive;
            final focused = buttonState.isFocused && _interactive;

            final (
              Color? fill,
              Color ink,
              Color? borderColor,
            ) = switch (preset) {
              UiMixButtonStyle.primary => (
                hover ? c.accentHover : c.accent,
                c.onAccent,
                null,
              ),
              UiMixButtonStyle.secondary => (
                hover ? c.recessed : c.surface,
                c.textStrong,
                c.borderInput,
              ),
              UiMixButtonStyle.soft => (
                hover
                    ? Color.lerp(c.accentTint, c.accent, 0.14)!
                    : c.accentTint,
                c.accentCopy,
                null,
              ),
              UiMixButtonStyle.ghost => (
                hover ? c.hoverOverlay : UiColors.transparent,
                hover ? c.textStrong : c.textBody,
                null,
              ),
              UiMixButtonStyle.dangerPrimary => (
                hover ? Color.lerp(c.error, UiColors.black, 0.12)! : c.error,
                UiColors.white,
                null,
              ),
              UiMixButtonStyle.danger => (
                hover ? c.errorBg : UiColors.transparent,
                c.textStrong,
                c.error,
              ),
              UiMixButtonStyle.link => (
                null,
                hover ? c.accentCopyHover : c.accentCopy,
                null,
              ),
            };

            Widget body = _buildContent(
              fg: ink,
              resolvedIcon: resolvedIcon,
              gap: 6.0,
              textStyle: UiType.textStyle(
                _fontSize,
                weight: FontWeight.w600,
                color: ink,
              ),
            );

            if (preset != UiMixButtonStyle.link) {
              var boxStyle = BoxStyler()
                  .padding(EdgeInsetsGeometryMix.symmetric(horizontal: hPad))
                  .borderRadius(BorderRadiusGeometryMix.circular(tokens.button))
                  .animate(
                    AnimationConfig.curve(
                      duration: tokens.fast,
                      curve: tokens.ease,
                    ),
                  );
              if (fill != null) {
                boxStyle = boxStyle.color(fill);
              }
              if (focused) {
                boxStyle = boxStyle.border(
                  BoxBorderMix.all(BorderSideMix.color(c.accent).width(1.5)),
                );
              } else if (borderColor != null) {
                boxStyle = boxStyle.border(
                  BoxBorderMix.all(BorderSideMix.color(borderColor).width(1.0)),
                );
              }
              final decorated = Box(
                style: boxStyle,
                child: Center(widthFactor: 1, heightFactor: 1, child: body),
              );
              body = LayoutBuilder(
                builder: (context, constraints) {
                  final h = constraints.maxHeight < targetHeight
                      ? constraints.maxHeight
                      : targetHeight;
                  return SizedBox(height: h, child: decorated);
                },
              );
            }
            if (fullWidth) body = SizedBox(width: double.infinity, child: body);

            return SelectionRing(
              on: focused || stopView.selected,
              radius: tokens.button,
              child: Transform.translate(
                offset: Offset(0, pressed ? 1 : 0),
                child: body,
              ),
            );
          },
        ),
      ),
    );

    return _wrapTooltipAndSemantics(c, tokens, result);
  }
}
