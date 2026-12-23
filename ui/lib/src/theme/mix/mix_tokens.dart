import 'dart:math' as math;

import 'package:flutter/material.dart';

import '../colors/ui_colors.dart';
import '../tokens/ui_tokens.dart';
import 'ui_theme.dart';

export '../tokens/ui_tokens.dart' show UiDensity;

part 'mix_theme_seeds.dart';

enum UiRadiusScale {
  sharp(0.4),
  fluent(1.0),
  pill(1.8);

  const UiRadiusScale(this.factor);

  final double factor;
}

enum UiMotionMode {
  snappy(0.72),
  spring(1.0),
  reduced(0.0);

  const UiMotionMode(this.durationFactor);

  final double durationFactor;
}

double contrastRatio(Color a, Color b) {
  final l1 = a.computeLuminance();
  final l2 = b.computeLuminance();
  final lighter = math.max(l1, l2);
  final darker = math.min(l1, l2);
  return (lighter + 0.05) / (darker + 0.05);
}

Color deriveOnAccent(Color accent) {
  const lightInk = Color(0xFFFFFFFF);
  const darkInk = Color(0xFF17140F);
  return contrastRatio(accent, lightInk) >= contrastRatio(accent, darkInk)
      ? lightInk
      : darkInk;
}

String wcagContrastGrade(double ratio) {
  if (ratio >= 7.0) return 'AAA';
  if (ratio >= 4.5) return 'AA';
  if (ratio >= 3.0) return 'AA Large';
  return 'Fail';
}

final class UiSeedThemeScope extends StatelessWidget {
  const UiSeedThemeScope({
    super.key,
    required this.seeds,
    required this.child,
    this.wrapTheme = true,
  });

  final UiThemeSeeds seeds;
  final Widget child;
  final bool wrapTheme;

  @override
  Widget build(BuildContext context) {
    final surface = Material(type: MaterialType.transparency, child: child);
    if (!wrapTheme) return surface;
    return Theme(data: seeds.toThemeData(), child: surface);
  }
}
