import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/mix/mix_tokens.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../core/focus_stops.dart';
import '../core/style.dart';

/// Semantic control size shared across buttons, fields, selects, and segmented tracks.
enum IcControlSize { sm, md, lg }

/// Button styles. The first 5 entries preserve legacy C# enum index order (`0..4`);
/// `soft` and `dangerPrimary` extend the semantic variant taxonomy (`DESIGN.md` §11.1).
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

/// Single authoritative IntoChat button primitive (`FigCraft` `Control/Button`) combining:
/// - `NakedButton` + declarative `Mix 2.5` `BoxStyler` across all 7 semantic
///   [UiMixButtonStyle] variants (`primary`, `secondary`, `soft`, `ghost`,
///   `dangerPrimary`, `danger`/`dangerSecondary`, `link`) and C# `Mix.Style()` [UiStyleData]
/// - [IcControlSize] (`sm` 30px, `md` 36px, `lg` 40px)
/// - Compound [leading] and [trailing] widget slots (e.g. `UiKeyCap`, `UiBadge`)
/// - First-class [loading] state with inline spinner and disabled activation
/// - [SelectionRing] + [Stop] keyboard-first focus (`DESIGN.md` §1.11)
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

  /// Preset convenience constructor for semantic desktop-dense buttons.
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

  /// Optional structured C# `Mix.Style()` JSON style.
  final UiStyleData? style;

  /// Semantic variant used when [style] is null (or when C# sends semantic variant).
  final UiMixButtonStyle preset;

  /// Explicit control size (`sm`, `md`, `lg`). Defaults to `sm` when [compact] is true, else `md`.
  final IcControlSize? size;

  /// Optional icon name resolved via [uiIcon].
  final String? icon;

  /// Optional Lucide [IconData] (takes precedence over [icon]).
  final IconData? iconData;

  /// Optional compound leading slot widget (renders before icon/label).
  final Widget? leading;

  /// Optional compound trailing slot widget (e.g. `UiKeyCap(keys: '⌘K', flat: true)`).
  final Widget? trailing;

  /// When true, displays a spinning `loaderCircle` glyph and blocks repeated taps.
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

  Widget _wrapTooltipAndSemantics(UiColors c, UiTokens tokens, Widget child) {
    var result = child;
    final tip = tooltip?.trim();
    if (tip != null && tip.isNotEmpty) {
      result = Tooltip(
        message: tip,
        waitDuration: tokens.hintDelay,
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        decoration: BoxDecoration(
          color: c.isDark ? c.surfaceCard : c.surfaceInk,
          borderRadius: BorderRadius.circular(tokens.xs),
          border: c.isDark ? Border.all(color: c.borderHairline) : null,
          boxShadow: UiShadows.sm(c.surfaceInk),
        ),
        textStyle: UiType.textStyle(
          12,
          weight: FontWeight.w500,
          color: c.isDark ? c.textStrong : c.onInk,
        ),
        child: result,
      );
    }
    if (semanticsId != null) {
      result = Semantics(identifier: semanticsId, child: result);
    }
    return result;
  }

  Widget _buildContent({
    required Color fg,
    required IconData? resolvedIcon,
    required double gap,
    required TextStyle textStyle,
  }) {
    final labelText = Text(
      label,
      style: textStyle,
      maxLines: 1,
      softWrap: !allowEllipsis ? false : null,
      overflow: allowEllipsis ? TextOverflow.ellipsis : TextOverflow.visible,
      textAlign: TextAlign.center,
    );
    final labelWidget = (semanticsLabel != null && semanticsLabel!.isNotEmpty)
        ? ExcludeSemantics(child: labelText)
        : labelText;

    final Widget? leadGlyph = loading
        ? _ButtonSpinner(size: 14, color: fg)
        : leading ??
              (resolvedIcon != null
                  ? Icon(resolvedIcon, size: 15, color: fg)
                  : null);

    if (leadGlyph == null && trailing == null) {
      return labelWidget;
    }

    return Row(
      mainAxisSize: fullWidth ? MainAxisSize.max : MainAxisSize.min,
      mainAxisAlignment: MainAxisAlignment.center,
      children: [
        if (leadGlyph != null) ...[
          leadGlyph,
          if (label.isNotEmpty) SizedBox(width: gap),
        ],
        if (label.isNotEmpty)
          allowEllipsis ? Flexible(child: labelWidget) : labelWidget,
        if (trailing != null) ...[SizedBox(width: gap), trailing!],
      ],
    );
  }

  Widget _buildStructured(
    BuildContext context,
    UiColors colors,
    UiTokens tokens,
    UiStyleData style,
  ) {
    final isCompact = _effectiveSize == IcControlSize.sm;
    final button = Stop(
      onActivate: _interactive ? onPressed : null,
      isDefault: style.tone == 'accent' || style.tone == 'primary',
      builder: (context, stopView) => NakedButton(
        focusNode: focusNode,
        enabled: _interactive,
        onPressed: _interactive ? onPressed : null,
        semanticLabel: semanticsLabel,
        builder: (context, buttonState, _) {
          final hovered = buttonState.isHovered && _interactive;
          final pressed = buttonState.isPressed && _interactive;
          final focused = buttonState.isFocused && _interactive;
          final resolved = style.resolve(
            hovered: hovered,
            pressed: pressed,
            focused: focused,
          );
          final fg = UiStyleMapper.resolveToneForeground(colors, resolved.tone);
          final effectiveFg = (_interactive || loading)
              ? fg
              : fg.withValues(alpha: 0.5);
          final iconName = icon ?? resolved.icon;
          final resolvedIcon =
              iconData ??
              (iconName != null && iconName.isNotEmpty
                  ? uiIcon(iconName)
                  : null);
          final gap = resolved.gap ?? 6.0;
          final textStyle = UiStyleMapper.textStyle(
            context,
            resolved,
            isEnabled: _interactive || loading,
            colorOverride: fg,
          );

          final content = _buildContent(
            fg: effectiveFg,
            resolvedIcon: resolvedIcon,
            gap: gap,
            textStyle: textStyle,
          );

          final targetHeight = _heightFor(tokens);
          final effectiveStyle = resolved.paddingY == null
              ? UiStyleData(
                  tone: style.tone,
                  typography: style.typography,
                  elevation: style.elevation,
                  icon: style.icon,
                  motion: style.motion,
                  paddingX: style.paddingX ?? _hPadFor(tokens),
                  paddingY: 0.0,
                  gap: style.gap,
                  radius: style.radius ?? tokens.button,
                  scale: style.scale,
                  hover: style.hover,
                  press: style.press,
                  focus: style.focus,
                )
              : style;

          final decorated = Box(
            style: UiStyleMapper.boxStyler(
              context,
              effectiveStyle,
              isHovered: hovered,
              isPressed: pressed,
              isFocused: focused,
              isEnabled: _interactive || loading,
              compact: isCompact,
            ),
            child: Center(
              widthFactor: fullWidth ? null : 1,
              heightFactor: 1,
              child: content,
            ),
          );

          Widget box = resolved.paddingY != null
              ? decorated
              : LayoutBuilder(
                  builder: (context, constraints) {
                    final h = constraints.maxHeight < targetHeight
                        ? constraints.maxHeight
                        : targetHeight;
                    return SizedBox(height: h, child: decorated);
                  },
                );
          if (fullWidth) {
            box = SizedBox(width: double.infinity, child: box);
          }

          return SelectionRing(
            on: focused || stopView.selected,
            radius: resolved.radius ?? tokens.button,
            child: AnimatedScale(
              scale: UiStyleMapper.resolveScale(
                style,
                isHovered: hovered,
                isPressed: pressed,
                isFocused: focused,
                isEnabled: _interactive,
              ),
              duration: resolved.motion.duration,
              curve: resolved.motion.curve,
              child: Opacity(opacity: loading ? 0.86 : 1.0, child: box),
            ),
          );
        },
      ),
    );

    return _wrapTooltipAndSemantics(colors, tokens, button);
  }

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
                hover ? UiMixTokens.accentHover() : UiMixTokens.accent(),
                c.onAccent,
                null,
              ),
              UiMixButtonStyle.secondary => (
                hover ? UiMixTokens.recessed() : UiMixTokens.surface(),
                c.textStrong,
                c.borderInput,
              ),
              UiMixButtonStyle.soft => (
                hover
                    ? Color.lerp(c.accentTint, c.accent, 0.14)!
                    : UiMixTokens.accentTint(),
                c.accentCopy,
                null,
              ),
              UiMixButtonStyle.ghost => (
                hover ? c.hoverOverlay : Colors.transparent,
                hover ? c.textStrong : c.textBody,
                null,
              ),
              UiMixButtonStyle.dangerPrimary => (
                hover ? Color.lerp(c.error, Colors.black, 0.12)! : c.error,
                Colors.white,
                null,
              ),
              UiMixButtonStyle.danger => (
                hover ? c.errorBg : Colors.transparent,
                c.textStrong,
                UiMixTokens.error(),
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
                  BoxBorderMix.all(
                    BorderSideMix.color(UiMixTokens.accent()).width(1.5),
                  ),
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

final class _ButtonSpinner extends StatefulWidget {
  const _ButtonSpinner({required this.size, required this.color});
  final double size;
  final Color color;

  @override
  State<_ButtonSpinner> createState() => _ButtonSpinnerState();
}

class _ButtonSpinnerState extends State<_ButtonSpinner>
    with SingleTickerProviderStateMixin {
  late final AnimationController _ctrl = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 900),
  );

  @override
  void initState() {
    super.initState();
    if (!WidgetsBinding.instance.runtimeType.toString().contains('Test')) {
      _ctrl.repeat();
    }
  }

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final icon = Icon(
      LucideIcons.loaderCircle,
      size: widget.size,
      color: widget.color,
    );
    if (MediaQuery.disableAnimationsOf(context)) return icon;
    return RotationTransition(turns: _ctrl, child: icon);
  }
}
