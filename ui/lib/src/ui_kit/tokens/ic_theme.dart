import 'dart:ui' show lerpDouble;

import 'package:flutter/material.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Single canonical Design System [ThemeExtension] for IntoChat OS (Option C).
///
/// Replaces the 4-layer token bridge (`FigCraft -> UiColors/UiTokens -> UiMixTokens -> ThemeData`)
/// with one lean, immutable extension directly backed by `figcraft_tokens.g.dart`.
///
/// Consumed via `IcTheme.of(context)` in every native window, VibeOS `IScreen`,
/// and Widgetbook story — zero `MixScope` required.
@immutable
final class IcTheme extends ThemeExtension<IcTheme> {
  const IcTheme({
    required this.brightness,
    required this.page,
    required this.surface,
    required this.elevated,
    required this.recessed,
    required this.ink,
    required this.strong,
    required this.body,
    required this.muted,
    required this.subtle,
    required this.accent,
    required this.accentHover,
    required this.accentTint,
    required this.onAccent,
    required this.hairline,
    required this.borderStrong,
    required this.done,
    required this.working,
    required this.error,
    this.spaceXs = IcFoundation.space4,
    this.spaceSm = IcFoundation.space8,
    this.spaceMd = IcFoundation.space16,
    this.spaceLg = IcFoundation.space24,
    this.spaceXl = IcFoundation.space32,
    this.radiusSm = IcFoundation.radiusSm,
    this.radiusControl = IcFoundation.radiusButton,
    this.radiusInput = IcFoundation.radiusInput,
    this.radiusCard = IcFoundation.radiusCard,
    this.radiusPanel = IcFoundation.radiusPanel,
    this.radiusPill = IcFoundation.radiusPill,
    this.controlHeight = IcDensityComfortable.controlHeightMd,
    this.rowHeight = IcDensityComfortable.rowHeight,
    this.motionFast = const Duration(milliseconds: 120),
    this.motionBase = const Duration(milliseconds: 200),
    this.reducedMotion = false,
  });

  /// Canonical Warm Paper Light theme generated directly from FigCraft tokens.
  static const light = IcTheme(
    brightness: Brightness.light,
    page: IcSemantic.surfacePage,
    surface: IcSemantic.surfaceCard,
    elevated: IcSemantic.surfaceElevated,
    recessed: IcSemantic.surfaceSunk,
    ink: IcSemantic.surfaceInk,
    strong: IcSemantic.inkStrong,
    body: Color(0xFF2D2923),
    muted: Color(0xFF6B655B),
    subtle: Color(0xFF8C857A),
    accent: Color(0xFF2563EB),
    accentHover: Color(0xFF1D4ED8),
    accentTint: Color(0x1A2563EB),
    onAccent: Color(0xFFFFFFFF),
    hairline: Color(0x1F17140F),
    borderStrong: Color(0x3817140F),
    done: Color(0xFF15803D),
    working: Color(0xFFB45309),
    error: Color(0xFFB91C1C),
  );

  /// Canonical Warm Paper Dark theme generated directly from FigCraft tokens.
  static const dark = IcTheme(
    brightness: Brightness.dark,
    page: IcSemanticWarmPaperDark.surfacePage,
    surface: IcSemanticWarmPaperDark.surfaceCard,
    elevated: IcSemanticWarmPaperDark.surfaceElevated,
    recessed: IcSemanticWarmPaperDark.surfaceSunk,
    ink: IcSemanticWarmPaperDark.surfaceInk,
    strong: IcSemanticWarmPaperDark.inkStrong,
    body: Color(0xFFE2DDD4),
    muted: Color(0xFFA39C91),
    subtle: Color(0xFF7B756B),
    accent: Color(0xFF3B82F6),
    accentHover: Color(0xFF60A5FA),
    accentTint: Color(0x263B82F6),
    onAccent: Color(0xFFFFFFFF),
    hairline: Color(0x1FF5F2EC),
    borderStrong: Color(0x38F5F2EC),
    done: Color(0xFF22C55E),
    working: Color(0xFFF59E0B),
    error: Color(0xFFEF4444),
  );

  /// Bridges any legacy [UiColors] + [UiTokens] preset into [IcTheme].
  factory IcTheme.fromLegacy(UiColors c, UiTokens t) => IcTheme(
    brightness: c.brightness,
    page: c.page,
    surface: c.surface,
    elevated: c.elevated,
    recessed: c.recessed,
    ink: c.ink,
    strong: c.strong,
    body: c.body,
    muted: c.muted,
    subtle: c.subtle,
    accent: c.accent,
    accentHover: c.accentHover,
    accentTint: c.accentTint,
    onAccent: c.onAccent,
    hairline: c.hairline,
    borderStrong: c.borderStrong,
    done: c.done,
    working: c.working,
    error: c.error,
    spaceXs: t.p4,
    spaceSm: t.p8,
    spaceMd: t.p16,
    spaceLg: t.p24,
    spaceXl: t.p32,
    radiusSm: t.sm,
    radiusControl: t.button,
    radiusInput: t.input,
    radiusCard: t.card,
    radiusPanel: t.panel,
    radiusPill: t.pill,
    controlHeight: t.buttonHeight,
    rowHeight: t.rowHeight,
  );

  final Brightness brightness;
  final Color page;
  final Color surface;
  final Color elevated;
  final Color recessed;
  final Color ink;
  final Color strong;
  final Color body;
  final Color muted;
  final Color subtle;
  final Color accent;
  final Color accentHover;
  final Color accentTint;
  final Color onAccent;
  final Color hairline;
  final Color borderStrong;
  final Color done;
  final Color working;
  final Color error;

  final double spaceXs;
  final double spaceSm;
  final double spaceMd;
  final double spaceLg;
  final double spaceXl;

  final double radiusSm;
  final double radiusControl;
  final double radiusInput;
  final double radiusCard;
  final double radiusPanel;
  final double radiusPill;

  final double controlHeight;
  final double rowHeight;
  final Duration motionFast;
  final Duration motionBase;
  final bool reducedMotion;

  bool get isDark => brightness == Brightness.dark;

  Duration effectiveDuration(Duration d) => reducedMotion ? Duration.zero : d;

  static IcTheme of(BuildContext context) {
    final ext = Theme.of(context).extension<IcTheme>();
    if (ext != null) return ext;
    return Theme.of(context).brightness == Brightness.dark ? dark : light;
  }

  @override
  IcTheme copyWith({
    Brightness? brightness,
    Color? page,
    Color? surface,
    Color? elevated,
    Color? recessed,
    Color? ink,
    Color? strong,
    Color? body,
    Color? muted,
    Color? subtle,
    Color? accent,
    Color? accentHover,
    Color? accentTint,
    Color? onAccent,
    Color? hairline,
    Color? borderStrong,
    Color? done,
    Color? working,
    Color? error,
    double? spaceXs,
    double? spaceSm,
    double? spaceMd,
    double? spaceLg,
    double? spaceXl,
    double? radiusSm,
    double? radiusControl,
    double? radiusInput,
    double? radiusCard,
    double? radiusPanel,
    double? radiusPill,
    double? controlHeight,
    double? rowHeight,
    Duration? motionFast,
    Duration? motionBase,
    bool? reducedMotion,
  }) => IcTheme(
    brightness: brightness ?? this.brightness,
    page: page ?? this.page,
    surface: surface ?? this.surface,
    elevated: elevated ?? this.elevated,
    recessed: recessed ?? this.recessed,
    ink: ink ?? this.ink,
    strong: strong ?? this.strong,
    body: body ?? this.body,
    muted: muted ?? this.muted,
    subtle: subtle ?? this.subtle,
    accent: accent ?? this.accent,
    accentHover: accentHover ?? this.accentHover,
    accentTint: accentTint ?? this.accentTint,
    onAccent: onAccent ?? this.onAccent,
    hairline: hairline ?? this.hairline,
    borderStrong: borderStrong ?? this.borderStrong,
    done: done ?? this.done,
    working: working ?? this.working,
    error: error ?? this.error,
    spaceXs: spaceXs ?? this.spaceXs,
    spaceSm: spaceSm ?? this.spaceSm,
    spaceMd: spaceMd ?? this.spaceMd,
    spaceLg: spaceLg ?? this.spaceLg,
    spaceXl: spaceXl ?? this.spaceXl,
    radiusSm: radiusSm ?? this.radiusSm,
    radiusControl: radiusControl ?? this.radiusControl,
    radiusInput: radiusInput ?? this.radiusInput,
    radiusCard: radiusCard ?? this.radiusCard,
    radiusPanel: radiusPanel ?? this.radiusPanel,
    radiusPill: radiusPill ?? this.radiusPill,
    controlHeight: controlHeight ?? this.controlHeight,
    rowHeight: rowHeight ?? this.rowHeight,
    motionFast: motionFast ?? this.motionFast,
    motionBase: motionBase ?? this.motionBase,
    reducedMotion: reducedMotion ?? this.reducedMotion,
  );

  @override
  IcTheme lerp(ThemeExtension<IcTheme>? other, double t) {
    if (other is! IcTheme) return this;
    return IcTheme(
      brightness: t < 0.5 ? brightness : other.brightness,
      page: Color.lerp(page, other.page, t)!,
      surface: Color.lerp(surface, other.surface, t)!,
      elevated: Color.lerp(elevated, other.elevated, t)!,
      recessed: Color.lerp(recessed, other.recessed, t)!,
      ink: Color.lerp(ink, other.ink, t)!,
      strong: Color.lerp(strong, other.strong, t)!,
      body: Color.lerp(body, other.body, t)!,
      muted: Color.lerp(muted, other.muted, t)!,
      subtle: Color.lerp(subtle, other.subtle, t)!,
      accent: Color.lerp(accent, other.accent, t)!,
      accentHover: Color.lerp(accentHover, other.accentHover, t)!,
      accentTint: Color.lerp(accentTint, other.accentTint, t)!,
      onAccent: Color.lerp(onAccent, other.onAccent, t)!,
      hairline: Color.lerp(hairline, other.hairline, t)!,
      borderStrong: Color.lerp(borderStrong, other.borderStrong, t)!,
      done: Color.lerp(done, other.done, t)!,
      working: Color.lerp(working, other.working, t)!,
      error: Color.lerp(error, other.error, t)!,
      spaceXs: lerpDouble(spaceXs, other.spaceXs, t)!,
      spaceSm: lerpDouble(spaceSm, other.spaceSm, t)!,
      spaceMd: lerpDouble(spaceMd, other.spaceMd, t)!,
      spaceLg: lerpDouble(spaceLg, other.spaceLg, t)!,
      spaceXl: lerpDouble(spaceXl, other.spaceXl, t)!,
      radiusSm: lerpDouble(radiusSm, other.radiusSm, t)!,
      radiusControl: lerpDouble(radiusControl, other.radiusControl, t)!,
      radiusInput: lerpDouble(radiusInput, other.radiusInput, t)!,
      radiusCard: lerpDouble(radiusCard, other.radiusCard, t)!,
      radiusPanel: lerpDouble(radiusPanel, other.radiusPanel, t)!,
      radiusPill: lerpDouble(radiusPill, other.radiusPill, t)!,
      controlHeight: lerpDouble(controlHeight, other.controlHeight, t)!,
      rowHeight: lerpDouble(rowHeight, other.rowHeight, t)!,
      motionFast: t < 0.5 ? motionFast : other.motionFast,
      motionBase: t < 0.5 ? motionBase : other.motionBase,
      reducedMotion: t < 0.5 ? reducedMotion : other.reducedMotion,
    );
  }
}
