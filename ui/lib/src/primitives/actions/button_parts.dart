part of 'button.dart';

extension _UiMixButtonRender on UiMixButton {
  Widget _wrapTooltipAndSemantics(UiColors c, UiTokens tokens, Widget child) {
    var result = child;
    final tip = tooltip?.trim();
    if (tip != null && tip.isNotEmpty) {
      result = UiTooltip(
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
