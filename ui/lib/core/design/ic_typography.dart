import 'package:flutter/widgets.dart';

import 'ic_palette.dart';

/// Authoritative IntoChat OS Typography (DESIGN.md §3 & §18).
/// Strictly Inter + InterDisplay with tabular figures (tnum) — zero monospace fonts.
@immutable
final class IcTypography {
  const IcTypography({
    required this.display,
    required this.h1,
    required this.h2,
    required this.h3,
    required this.body,
    required this.bodyMuted,
    required this.controlLabel,
    required this.caption,
    required this.code,
    required this.codeSmall,
  });

  static const String displayFamily = 'InterDisplay';
  static const String uiFamily = 'Inter';

  final TextStyle display;
  final TextStyle h1;
  final TextStyle h2;
  final TextStyle h3;
  final TextStyle body;
  final TextStyle bodyMuted;
  final TextStyle controlLabel;
  final TextStyle caption;
  final TextStyle code;
  final TextStyle codeSmall;

  /// Legacy aliases routed to tabular Inter (zero monospace).
  TextStyle get mono => code;
  TextStyle get monoSmall => codeSmall;

  factory IcTypography.forPalette(IcPalette colors) => IcTypography(
    display: TextStyle(
      fontFamily: displayFamily,
      fontSize: 24,
      height: 1.2,
      letterSpacing: -0.6,
      fontWeight: FontWeight.w700,
      color: colors.ink,
    ),
    h1: TextStyle(
      fontFamily: displayFamily,
      fontSize: 20,
      height: 1.25,
      letterSpacing: -0.45,
      fontWeight: FontWeight.w700,
      color: colors.ink,
    ),
    h2: TextStyle(
      fontFamily: displayFamily,
      fontSize: 16,
      height: 1.3,
      letterSpacing: -0.35,
      fontWeight: FontWeight.w600,
      color: colors.ink,
    ),
    h3: TextStyle(
      fontFamily: uiFamily,
      fontSize: 14,
      height: 1.35,
      letterSpacing: -0.2,
      fontWeight: FontWeight.w600,
      color: colors.ink,
    ),
    body: TextStyle(
      fontFamily: uiFamily,
      fontSize: 14,
      height: 1.6,
      fontWeight: FontWeight.w400,
      color: colors.ink,
    ),
    bodyMuted: TextStyle(
      fontFamily: uiFamily,
      fontSize: 13,
      height: 1.45,
      fontWeight: FontWeight.w400,
      color: colors.inkMuted,
    ),
    controlLabel: TextStyle(
      fontFamily: uiFamily,
      fontSize: 13,
      height: 1.25,
      fontWeight: FontWeight.w500,
      color: colors.ink,
    ),
    caption: TextStyle(
      fontFamily: uiFamily,
      fontSize: 11.5,
      height: 1.35,
      fontWeight: FontWeight.w500,
      color: colors.inkMuted,
    ),
    code: TextStyle(
      fontFamily: uiFamily,
      fontSize: 12.5,
      height: 1.55,
      fontWeight: FontWeight.w400,
      fontFeatures: const [FontFeature.tabularFigures()],
      color: colors.ink,
    ),
    codeSmall: TextStyle(
      fontFamily: uiFamily,
      fontSize: 11.5,
      height: 1.4,
      fontWeight: FontWeight.w500,
      fontFeatures: const [FontFeature.tabularFigures()],
      color: colors.inkMuted,
    ),
  );
}
