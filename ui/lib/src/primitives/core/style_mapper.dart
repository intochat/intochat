part of 'style.dart';

abstract final class UiStyleMapper {
  static Color resolveToneBackground(UiColors colors, String tone) =>
      switch (tone.trim().toLowerCase()) {
        'accent' || 'primary' => colors.accent,
        'accentstrong' || 'accent-strong' => colors.accentHover,
        'accenttint' || 'accent-tint' => colors.accentTint,
        'success' || 'done' => colors.done,
        'warning' || 'working' => colors.working,
        'danger' || 'error' => colors.error,
        'subtle' || 'recessed' => colors.recessed,
        'elevated' => colors.elevated,
        'ghost' || 'link' || 'transparent' => UiColors.transparent,
        'card' || 'secondary' => colors.surface,
        'canvas' => colors.page,
        _ => colors.surface,
      };

  static bool _isTransparentTone(String tone) =>
      switch (tone.trim().toLowerCase()) {
        'ghost' || 'link' || 'transparent' => true,
        _ => false,
      };

  static Color resolveToneForeground(UiColors colors, String tone) =>
      switch (tone.trim().toLowerCase()) {
        'accent' ||
        'primary' ||
        'accentstrong' ||
        'accent-strong' => colors.onAccent,
        'success' || 'done' =>
          colors.done.computeLuminance() > 0.42
              ? colors.surfaceInk
              : UiColors.white,
        'warning' || 'working' =>
          colors.working.computeLuminance() > 0.42
              ? colors.surfaceInk
              : UiColors.white,
        'danger' || 'error' =>
          colors.error.computeLuminance() > 0.42
              ? colors.surfaceInk
              : UiColors.white,
        'accenttint' || 'accent-tint' || 'link' => colors.accentCopy,
        'ghost' => colors.body,
        _ => colors.strong,
      };

  static List<BoxShadow> elevationShadows(UiColors colors, String elevation) =>
      switch (elevation.trim().toLowerCase()) {
        'subtle' || 'xs' => UiShadows.xs(colors),
        'raised' || 'sm' => UiShadows.sm(colors),
        'floating' || 'md' => UiShadows.md(colors),
        'overlay' || 'lg' => UiShadows.lg(colors),
        _ => const <BoxShadow>[],
      };

  static bool _isNeutralTone(String tone) =>
      switch (tone.trim().toLowerCase()) {
        'accent' ||
        'primary' ||
        'accentstrong' ||
        'accent-strong' ||
        'accenttint' ||
        'accent-tint' ||
        'link' ||
        'success' ||
        'done' ||
        'warning' ||
        'working' ||
        'danger' ||
        'error' => false,
        _ => true,
      };

  static TextStyle textStyle(
    BuildContext context,
    UiStyleData style, {
    bool isEnabled = true,
    Color? colorOverride,
  }) {
    final colors = UiColors.of(context);
    final baseFg = colorOverride ?? resolveToneForeground(colors, style.tone);
    final fg = isEnabled ? baseFg : baseFg.withValues(alpha: 0.5);
    final bodyBaseFg =
        colorOverride ??
        (_isNeutralTone(style.tone)
            ? colors.textBody
            : resolveToneForeground(colors, style.tone));
    final bodyFg = isEnabled ? bodyBaseFg : bodyBaseFg.withValues(alpha: 0.5);
    final metaBaseFg = colorOverride ?? colors.textMuted;
    final metaFg = isEnabled ? metaBaseFg : metaBaseFg.withValues(alpha: 0.5);

    return switch (style.typography.trim().toLowerCase()) {
      'display' => UiType.displayStyle(20, weight: FontWeight.w700, color: fg),
      'heading' ||
      'title' => UiType.displayStyle(15, weight: FontWeight.w700, color: fg),
      'label' => UiType.textStyle(13, weight: FontWeight.w600, color: fg),
      'body' => UiType.textStyle(
        14,
        weight: FontWeight.w400,
        color: bodyFg,
        height: 1.5,
      ),
      'meta' || 'secondary' => UiType.textStyle(
        13,
        weight: FontWeight.w400,
        color: metaFg,
      ),
      'caption' => UiType.textStyle(12.5, weight: FontWeight.w400, color: fg),
      'group' => UiType.textStyle(
        11.5,
        weight: FontWeight.w700,
        color: fg,
        letterSpacing: 0.6,
      ),
      'metric' => UiType.textStyle(
        15,
        weight: FontWeight.w600,
        color: fg,
        tnum: true,
      ),
      'tabular' ||
      'code' => UiType.tabularStyle(13, weight: FontWeight.w500, color: fg),
      _ => UiType.textStyle(14, weight: FontWeight.w400, color: fg),
    };
  }

  static double resolveScale(
    UiStyleData style, {
    bool isHovered = false,
    bool isPressed = false,
    bool isFocused = false,
    bool isEnabled = true,
  }) {
    if (!isEnabled) return 1.0;
    final resolved = style.resolve(
      hovered: isHovered,
      pressed: isPressed,
      focused: isFocused,
    );
    return resolved.scale ?? (isPressed ? 0.97 : 1.0);
  }

  static BoxStyler boxStyler(
    BuildContext context,
    UiStyleData style, {
    bool isHovered = false,
    bool isPressed = false,
    bool isFocused = false,
    bool isEnabled = true,
    bool compact = false,
  }) {
    final colors = UiColors.of(context);
    final tokens = UiTokens.of(context);

    final activeHover = isHovered && isEnabled;
    final activePress = isPressed && isEnabled;
    final activeFocus = isFocused && isEnabled;

    final resolved = style.resolve(
      hovered: activeHover,
      pressed: activePress,
      focused: activeFocus,
    );

    final hasExplicitPressTone = activePress && style.press?.tone != null;
    final hasExplicitHoverTone = activeHover && style.hover?.tone != null;

    final isTransparent = _isTransparentTone(resolved.tone);
    final baseBg = resolveToneBackground(colors, resolved.tone);
    final recessed = colors.recessed;
    final Color effectiveBg;
    if (!isEnabled) {
      effectiveBg = isTransparent
          ? UiColors.transparent
          : baseBg.withValues(alpha: 0.45);
    } else if (activePress && !hasExplicitPressTone) {
      effectiveBg = isTransparent ? recessed : baseBg.withValues(alpha: 0.82);
    } else if (activeHover && !hasExplicitHoverTone) {
      effectiveBg = isTransparent
          ? recessed.withValues(alpha: 0.7)
          : baseBg.withValues(alpha: 0.92);
    } else {
      effectiveBg = baseBg;
    }

    final spaceSmall = tokens.spaceSmall;
    final spaceMedium = tokens.spaceMedium;
    final px = math.max(
      0.0,
      resolved.paddingX ??
          (compact ? tokens.p10 : math.max(10.0, spaceMedium - 2)),
    );
    final py = math.max(
      0.0,
      resolved.paddingY ??
          (compact ? math.max(4.0, spaceSmall - 3) : spaceSmall),
    );
    final resolvedRadius = resolved.radius != null
        ? math.max(0.0, resolved.radius!)
        : tokens.controlRadius;
    final borderRadius = BorderRadiusGeometryMix.circular(resolvedRadius);

    final normalizedTone = resolved.tone.trim().toLowerCase();
    final isGhostOrLink = normalizedTone == 'ghost' || normalizedTone == 'link';
    final isPrimaryFill =
        normalizedTone == 'accent' ||
        normalizedTone == 'primary' ||
        normalizedTone == 'accentstrong' ||
        normalizedTone == 'accent-strong' ||
        normalizedTone == 'danger' ||
        normalizedTone == 'error';
    final isTintedFill =
        normalizedTone == 'accenttint' || normalizedTone == 'accent-tint';

    final isSecondaryControl =
        normalizedTone == 'secondary' || normalizedTone == 'card';

    final Color borderColor;
    if (activeFocus) {
      borderColor = colors.focus;
    } else if (isGhostOrLink || isPrimaryFill) {
      borderColor = UiColors.transparent;
    } else if (isTintedFill) {
      borderColor = colors.accent.withValues(alpha: 0.35);
    } else if (isSecondaryControl) {
      borderColor = activeHover
          ? Color.lerp(colors.borderInput, colors.textStrong, 0.25)!
          : colors.borderInput;
    } else if (activeHover) {
      borderColor = colors.borderInput;
    } else {
      borderColor = colors.hairline;
    }

    var styler = BoxStyler()
        .color(effectiveBg)
        .padding(EdgeInsetsGeometryMix.symmetric(horizontal: px, vertical: py))
        .borderRadius(borderRadius)
        .border(
          BoxBorderMix.all(
            BorderSideMix.color(borderColor).width(activeFocus ? 1.5 : 1.0),
          ),
        )
        .animate(
          AnimationConfig.curve(
            duration: resolved.motion.duration,
            curve: resolved.motion.curve,
          ),
        );

    final shadows = elevationShadows(colors, resolved.elevation);
    if (shadows.isNotEmpty) {
      styler = styler.shadows([
        for (final s in shadows)
          BoxShadowMix(
            color: s.color,
            offset: s.offset,
            blurRadius: s.blurRadius,
            spreadRadius: s.spreadRadius,
          ),
      ]);
    }

    return styler;
  }

  static BoxStyler widgetStateBoxStyler(
    BuildContext context,
    UiStyleData style,
  ) {
    final base = boxStyler(context, style);
    final focused = boxStyler(context, style, isFocused: true);
    final hovered = boxStyler(context, style, isHovered: true);
    final pressed = boxStyler(context, style, isPressed: true);
    final disabled = boxStyler(context, style, isEnabled: false);

    return base
        .onFocused(focused)
        .onHovered(hovered)
        .onPressed(pressed)
        .onDisabled(disabled);
  }
}
