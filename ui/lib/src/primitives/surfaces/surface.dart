import 'dart:math' as math;
import 'dart:ui';

import 'package:flutter/material.dart';
import 'package:mix/mix.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/mix_tokens.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../core/style.dart';

Color uiKitShadowBase(BuildContext context) =>
    Theme.of(context).brightness == Brightness.dark
    ? Colors.black
    : UiColors.of(context).strong;

/// Reusable WinUI 3 / visionOS Acrylic Frosted Glass surface driven directly
/// by [UiColors] and [UiTokens].
final class UiAcrylicSurface extends StatelessWidget {
  const UiAcrylicSurface({
    super.key,
    required this.child,
    this.borderRadius,
    this.radius,
    this.padding,
    this.strong = false,
    this.blurSigma,
    this.sigmaOverride,
    this.fillColor,
    this.color,
    this.borderColor,
    this.shadows,
    this.specularTop = false,
  });

  final Widget child;
  final BorderRadius? borderRadius;
  final double? radius;
  final EdgeInsetsGeometry? padding;
  final bool strong;
  final double? blurSigma;
  final double? sigmaOverride;
  final Color? fillColor;
  final Color? color;
  final Color? borderColor;
  final List<BoxShadow>? shadows;
  final bool specularTop;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final cardRadius = UiMixTokens.cardRadius.resolve(context).x;
    final effectiveRadius =
        borderRadius ?? BorderRadius.circular(radius ?? cardRadius);
    final sigma = sigmaOverride ?? blurSigma ?? c.blurSigma;
    final fill =
        color ?? fillColor ?? (strong ? c.surfaceGlassStrong : c.surface);
    final border = borderColor ?? (c.isGlass ? c.specularBorder : c.hairline);

    final box = Container(
      decoration: BoxDecoration(
        color: fill,
        borderRadius: effectiveRadius,
        border: Border.all(color: border),
        boxShadow: shadows,
      ),
      child: ClipRRect(
        borderRadius: effectiveRadius,
        child: Container(
          padding: padding,
          decoration: specularTop
              ? BoxDecoration(
                  border: Border(
                    top: BorderSide(
                      color: c.acrylicSpecularTop,
                      width: 1.0,
                    ),
                  ),
                )
              : null,
          child: child,
        ),
      ),
    );

    if (sigma <= 0) return box;

    return ClipRRect(
      borderRadius: effectiveRadius,
      child: BackdropFilter(
        filter: ImageFilter.blur(sigmaX: sigma, sigmaY: sigma),
        child: box,
      ),
    );
  }
}

/// Visual elevation tier for [UiMixSurface].
enum UiMixSurfaceVariant { card, elevated, recessed }

/// Alias for [UiMixSurface] (`FigCraft` `Card`).
typedef UiCard = UiMixSurface;

/// Option B `mix` Surface primitive driven by [UiMixTokens], [UiColors], and
/// [UiTokens] for card, elevated, recessed, and glassmorphic containers.
final class UiMixSurface extends StatelessWidget {
  const UiMixSurface({
    super.key,
    required this.child,
    this.variant = UiMixSurfaceVariant.card,
    this.padding,
    this.radius,
    this.shadows,
    this.color,
    this.borderColor,
    this.blurSigma,
    this.style,
    this.semanticsId,
  });

  final Widget child;
  final UiMixSurfaceVariant variant;
  final EdgeInsetsGeometry? padding;
  final double? radius;
  final List<BoxShadow>? shadows;
  final Color? color;
  final Color? borderColor;
  final double? blurSigma;
  final UiStyleData? style;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final surfaceColor = UiMixTokens.surface.resolve(context);
    final recessedColor = UiMixTokens.recessed.resolve(context);
    final spaceMedium = math.max(0.0, UiMixTokens.spaceMedium.resolve(context));
    final cardPad = math.max(0.0, UiMixTokens.cardPad.resolve(context));
    final defaultPad = variant == UiMixSurfaceVariant.recessed
        ? spaceMedium
        : cardPad;
    final cardRadius = math.max(0.0, UiMixTokens.cardRadius.resolve(context).x);

    final styleShadows =
        shadows ??
        (style != null && style!.elevation != 'flat'
            ? UiStyleMapper.elevationShadows(colors, style!.elevation)
            : null);

    Widget surface;
    if (blurSigma != null ||
        colors.isGlass ||
        (styleShadows != null && styleShadows.isNotEmpty)) {
      final bg =
          color ??
          (style != null && style!.tone != 'default'
              ? UiStyleMapper.resolveToneBackground(colors, style!.tone)
              : switch (variant) {
                  UiMixSurfaceVariant.card => surfaceColor,
                  UiMixSurfaceVariant.elevated => surfaceColor,
                  UiMixSurfaceVariant.recessed => recessedColor,
                });
      final effectiveRadius = radius ?? style?.radius ?? cardRadius;
      final Color effectiveBorder =
          borderColor ??
          (colors.isGlass
              ? colors.specularBorder
              : UiMixTokens.hairline.resolve(context));
      surface = UiAcrylicSurface(
        radius: effectiveRadius,
        color: bg,
        borderColor: effectiveBorder,
        shadows: styleShadows ?? UiShadows.xs(colors),
        specularTop: variant != UiMixSurfaceVariant.recessed,
        padding:
            padding ??
            EdgeInsets.symmetric(
              horizontal: style?.paddingX ?? defaultPad,
              vertical: style?.paddingY ?? defaultPad,
            ),
        sigmaOverride: blurSigma ?? colors.blurSigma,
        child: child,
      );
    } else {
      final bg =
          color ??
          (style != null && style!.tone != 'default'
              ? UiStyleMapper.resolveToneBackground(colors, style!.tone)
              : switch (variant) {
                  UiMixSurfaceVariant.card => surfaceColor,
                  UiMixSurfaceVariant.elevated => colors.surfaceElevated,
                  UiMixSurfaceVariant.recessed => recessedColor,
                });
      final effectiveRadius = math.max(
        0.0,
        radius ?? style?.radius ?? cardRadius,
      );
      final borderRadius = BorderRadiusGeometryMix.circular(effectiveRadius);
      final effectiveBorder =
          borderColor ?? UiMixTokens.hairline.resolve(context);
      final px = math.max(0.0, style?.paddingX ?? defaultPad);
      final py = math.max(0.0, style?.paddingY ?? defaultPad);

      var boxStyle = BoxStyler()
          .color(bg)
          .borderRadius(borderRadius)
          .border(
            BoxBorderMix.all(BorderSideMix.color(effectiveBorder).width(1.0)),
          );

      if (padding == null) {
        boxStyle = boxStyle.padding(
          EdgeInsetsGeometryMix.symmetric(horizontal: px, vertical: py),
        );
      }

      if (variant == UiMixSurfaceVariant.elevated) {
        boxStyle = boxStyle.shadow(
          BoxShadowMix(
            color: colors.mixElevatedShadow,
            blurRadius: 12,
            offset: const Offset(0, 4),
          ),
        );
      } else if (variant == UiMixSurfaceVariant.card) {
        boxStyle = boxStyle.shadow(
          BoxShadowMix(
            color: colors.mixCardShadow,
            blurRadius: 3,
            offset: const Offset(0, 1),
          ),
        );
      }

      final innerChild = padding != null
          ? Padding(padding: padding!, child: child)
          : child;

      surface = Box(
        style: boxStyle,
        child: variant == UiMixSurfaceVariant.recessed
            ? innerChild
            : DecoratedBox(
                decoration: BoxDecoration(
                  borderRadius: BorderRadius.circular(effectiveRadius),
                  gradient: LinearGradient(
                    begin: Alignment.topCenter,
                    end: Alignment.bottomCenter,
                    stops: const [0.0, 0.06],
                    colors: [
                      colors.cardSpecularTop,
                      colors.cardSpecularBottom,
                    ],
                  ),
                ),
                child: innerChild,
              ),
      );
    }

    if (semanticsId == null) return surface;
    return Semantics(identifier: semanticsId, child: surface);
  }
}

